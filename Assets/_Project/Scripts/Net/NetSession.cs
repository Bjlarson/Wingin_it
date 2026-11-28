using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.InputSystem;
using WingingIt.Bots;
using WingingIt.CameraSystem;
using WingingIt.Flight;
using WingingIt.Input;
using WingingIt.Maps;
using WingingIt.Match;
using WingingIt.Profile;
using WingingIt.UI;
using WingingIt.World;

namespace WingingIt.Net
{
    /// <summary>
    /// Runs a network match in the <c>NetTest</c> scene: start a dedicated server, a host or a client (from the
    /// command line, <see cref="NetLaunch"/>, or the connect panel), load the map on each side with the game mode's
    /// pieces (airfields and their AA, banner stands, capture fields, the Ram Royale arena) and its arena, and give every
    /// client that's ready a <see cref="NetworkPlane"/> on the team with fewer players. Scene management is off: the
    /// server names the map and the mode in a message when a client connects, the client loads it itself and answers
    /// "ready" (naming the class it wants, or none), and only then gets its plane. Every peer makes its own copy of the
    /// mode's rules (<see cref="GameMode"/>) for what applies to each plane as it spawns (weapons off, ram damage).
    /// The match, its bots and its scoring are the <see cref="NetMatch"/>'s; the AA's sync the
    /// <see cref="NetAirDefense"/>'s. Ejection isn't networked yet, so network planes fly without it.
    /// </summary>
    [RequireComponent(typeof(NetworkManager), typeof(UnityTransport))]
    public class NetSession : MonoBehaviour
    {
        const string MapMessage = "WingingIt.Map";
        const string ReadyMessage = "WingingIt.Ready";

        [SerializeField] GameObject netPlanePrefab;
        [SerializeField] GameObject planePrefab;
        [SerializeField] FlightStats[] classes;
        [SerializeField] InputActionAsset actions;
        [SerializeField] FlightCameraRig cameraRig;
        [SerializeField] MapLoader mapLoader;
        [Tooltip("Spawns the mode's airfields and AA from the map's layout, on the server and every client alike.")]
        [SerializeField] ModePieceBuilder pieces;
        [Tooltip("The on-screen stick and buttons, woken for the local plane once it spawns (inactive until then).")]
        [SerializeField] TouchControlsUI touchControls;
        [SerializeField] string defaultMap = "Map_IslandV2";
        [SerializeField] ushort port = 7777;
        [Tooltip("Seconds between a plane dying and the server putting it back.")]
        [SerializeField] float respawnDelay = 3f;
        [Tooltip("How far from the middle of the map each team starts (m).")]
        [SerializeField] float spawnDistance = 600f;
        [Tooltip("Spawn height above the ground below (m), kept under the ceiling.")]
        [SerializeField] float spawnHeight = 300f;

        NetworkManager _net;
        LanDiscovery.Responder _lan;
        FlightHUD _hud;
        NetMatch _match;
        NetAirDefense _airDefense;
        string _map;
        MatchMode _mode = new TeamsMode();
        ModeArena _arena;

        public static NetSession Instance { get; private set; }

        public NetLaunch.Mode Mode { get; private set; }
        public string Status { get; private set; } = "Not connected";
        /// <summary>A client that lost (or was refused) its connection.</summary>
        public bool IsDisconnected { get; private set; }
        public float RespawnDelay => respawnDelay;
        public NetworkManager Network => _net;
        public NetMatch Match => _match;
        public NetAirDefense AirDefense => _airDefense;
        /// <summary>The chase camera (spectating follows another plane with it).</summary>
        public FlightCameraRig CameraRig => cameraRig;
        public IReadOnlyList<FlightStats> Classes => classes;
        /// <summary>The game mode's rules, the same on every peer (the server's choice, sent with the map).</summary>
        public MatchMode GameMode => _mode;
        /// <summary>Teams in the match: two, or one per pilot in a free-for-all.</summary>
        public int TeamCount => _mode.IsFreeForAll ? _mode.FreeForAllSize : 2;
        /// <summary>The plane this instance flies (client or host), once it has one.</summary>
        public NetworkPlane LocalPlane { get; private set; }

        public void Configure(GameObject netPlane, GameObject plane, FlightStats[] planeClasses, InputActionAsset inputActions,
            FlightCameraRig rig, MapLoader loader, ModePieceBuilder modePieces)
        {
            pieces = modePieces;
            netPlanePrefab = netPlane;
            planePrefab = plane;
            classes = planeClasses;
            actions = inputActions;
            cameraRig = rig;
            mapLoader = loader;
        }

        public void ConfigureControls(TouchControlsUI touch) => touchControls = touch;

        void Awake()
        {
            Instance = this;
            Time.timeScale = 1f; // the main menu freezes time while it's up; a network match never does
            Application.runInBackground = true; // an unfocused window must keep stepping, or its plane stalls
            _net = GetComponent<NetworkManager>();
            _match = GetComponent<NetMatch>();
            _airDefense = GetComponent<NetAirDefense>();
            var config = _net.NetworkConfig;
            config.NetworkTransport = GetComponent<UnityTransport>();
            config.EnableSceneManagement = false;
            config.TickRate = (uint)Mathf.RoundToInt(1f / Time.fixedDeltaTime); // send on the physics step's beat
            config.ConnectionApproval = true; // part of the config both sides must share; the server turns the full away
            if (!InPrefabLists(config, netPlanePrefab))
                _net.AddNetworkPrefab(netPlanePrefab);
            NetworkPlane.LocalPlaneSpawned += OnLocalPlaneSpawned;
        }

        /// <summary>
        /// Netcode keeps its own list of every network prefab in the project (<c>DefaultNetworkPrefabs</c>), which the
        /// manager uses; adding one of those again would register it twice.
        /// </summary>
        static bool InPrefabLists(NetworkConfig config, GameObject prefab)
        {
            foreach (var list in config.Prefabs.NetworkPrefabsLists)
                if (list != null)
                    foreach (var entry in list.PrefabList)
                        if (entry.Prefab == prefab)
                            return true;
            return false;
        }

        void OnDestroy()
        {
            NetworkPlane.LocalPlaneSpawned -= OnLocalPlaneSpawned;
            _lan?.Dispose();
            if (_arena != null)
                _arena.Restore();
            if (_mode.IsFreeForAll)
                PlaneVisuals.TeamColors = null;
            if (Instance == this)
                Instance = null;
        }

        /// <summary>The rules of the game mode card <paramref name="id"/> (Teams for none, or one that isn't playable).</summary>
        public static MatchMode CreateMode(string id)
        {
            foreach (var info in GameModeInfo.All)
                if (string.Equals(info.Id, id, StringComparison.OrdinalIgnoreCase) && info.IsPlayable)
                    return info.CreateMode();
            foreach (var info in GameModeInfo.All)
                if (info.Id == TeamsMode.Id)
                    return info.CreateMode();
            return new TeamsMode();
        }

        /// <summary>A plane was just put in play here, as the server does on its side: the mode's loadout limits.</summary>
        public void OnSpawned(PlaneController plane) => _mode.OnSpawned(plane);

        void Start()
        {
            var launch = NetLaunch.Current;
            if (launch.Port != 0)
                port = launch.Port;
            switch (launch.LaunchMode)
            {
                case NetLaunch.Mode.Server: StartServer(launch.Map); break;
                case NetLaunch.Mode.Host: StartHost(launch.Map); break;
                case NetLaunch.Mode.Client: StartClient(launch.Address); break;
            }
        }

        public void StartServer(string map) => StartCoroutine(Serve(map, host: false));
        public void StartHost(string map) => StartCoroutine(Serve(map, host: true));

        public void StartClient(string address)
        {
            Mode = NetLaunch.Mode.Client;
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Application.targetFrameRate = 30; // a headless test client (stress tests) leaves the CPU to the others
            Status = $"Connecting to {address}:{port}";
            GetComponent<UnityTransport>().SetConnectionData(address, port);
            _net.OnClientDisconnectCallback += OnDisconnected;
            if (!_net.StartClient())
            {
                Status = "Couldn't start the client";
                return;
            }
            _net.CustomMessagingManager.RegisterNamedMessageHandler(MapMessage, OnMapMessage);
            if (_match != null)
                _match.BeginClient();
            if (_airDefense != null)
                _airDefense.BeginClient();
        }

        IEnumerator Serve(string map, bool host)
        {
            Mode = host ? NetLaunch.Mode.Host : NetLaunch.Mode.Server;
            _mode = CreateMode(NetLaunch.Current.GameMode);
            if (!host)
                Application.targetFrameRate = 60; // a headless server would otherwise spin as fast as it can
            Status = "Loading map";
            yield return LoadMap(map);
            GetComponent<UnityTransport>().SetConnectionData("0.0.0.0", port);
            _net.ConnectionApprovalCallback = Approve;
            _net.OnClientConnectedCallback += OnClientConnected;
            _net.OnClientDisconnectCallback += OnDisconnected;
            if (!(host ? _net.StartHost() : _net.StartServer()))
            {
                Status = $"Couldn't listen on port {port}";
                yield break;
            }
            _net.CustomMessagingManager.RegisterNamedMessageHandler(ReadyMessage, OnReadyMessage);
            if (_match != null)
                _match.BeginServer();
            if (_airDefense != null)
                _airDefense.BeginServer();
            Status = $"{(host ? "Hosting" : "Serving")} {ModeName} on {_map}, port {port}";
            Debug.Log($"[Net] {Status}");
            StartLanDiscovery();
            if (host)
                SpawnPlane(_net.LocalClientId, NetLaunch.Current.ClassIndex, NetLaunch.EquippedSkin, NetLaunch.EquippedTrail,
                    NetLaunch.EquippedExplosion, NetLaunch.EquippedDecal);
        }

        IEnumerator LoadMap(string map)
        {
            _map = string.IsNullOrEmpty(map) ? defaultMap : map;
            yield return mapLoader.Load(_map, UseMap);
        }

        string ModeName => _mode.Info != null ? _mode.Info.Name : _mode.GetType().Name;

        /// <summary>
        /// The map is in: the mode's pieces spawn from its layout, the same on every peer, so the AA guns line up by
        /// place (<see cref="NetAirDefense"/>), the capture fields and stands by name, and bots patrol the layout's fight
        /// areas. Then the mode's arena, if the map has one for it, swaps in its play area and closes its airfields, and a
        /// free-for-all gives each pilot its own colour.
        /// </summary>
        void UseMap(MapDefinition map)
        {
            if (pieces == null || map == null)
                return;
            pieces.Configure(map, pieces.Kit);
            pieces.Build(_mode.LayoutId);
            _arena = ModeArena.For(_mode.ArenaId);
            if (_arena != null)
                _arena.Apply();
            if (_mode.IsFreeForAll)
                PlaneVisuals.TeamColors = FreeForAll.PilotColor;
            Debug.Log($"[Net] {map.name}, {ModeName}: {pieces.Airfields.Count} airfields, {AAGun.All.Count} AA guns, "
                + $"{BannerStand.All.Count} banner stands, {FieldDefenses.All.Count} capture fields, "
                + $"{(_arena != null ? $"arena {_arena.Radius:0} m" : "no arena")}, {pieces.FightAreas.Count} fight areas");
        }

        /// <summary>Where bots patrol: the arena's fight areas if it has any, else the layout's.</summary>
        IReadOnlyList<Vector3> FightAreas => _arena != null && _arena.FightAreas.Count > 0 ? _arena.FightAreas
            : pieces != null ? pieces.FightAreas : Array.Empty<Vector3>();

        // ---- Server ----

        /// <summary>Players connected (a host's own included), against <see cref="Capacity"/>.</summary>
        public int Players => _net.IsServer ? _net.ConnectedClientsIds.Count : 0;
        /// <summary>How many players the match takes: its planes (bots make way), or 16 with no bots.</summary>
        public int Capacity => _match != null && _match.TeamSize > 0
            ? _mode.IsFreeForAll ? _match.TeamSize : _match.TeamSize * TeamCount : 16;

        /// <summary>A full match turns new players away (quick-join looks elsewhere).</summary>
        void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false;
            response.Approved = request.ClientNetworkId == _net.LocalClientId || Players < Capacity;
            if (!response.Approved)
            {
                response.Reason = "Match full";
                Debug.Log($"[Net] Turned client {request.ClientNetworkId} away: {Players}/{Capacity}");
            }
        }

        /// <summary>Answers quick-join's queries on the local network (<see cref="LanDiscovery"/>).</summary>
        void StartLanDiscovery()
        {
            try
            {
                _lan = new LanDiscovery.Responder();
            }
            catch (System.Net.Sockets.SocketException e)
            {
                Debug.LogWarning($"[Net] No LAN discovery on port {LanDiscovery.Port}: {e.Message}");
            }
        }

        float _emptyFor;
        bool _stopping;

        /// <summary>
        /// A hosted server stops itself once nobody has been on it for <see cref="NetLaunch.Options.ExitWhenEmpty"/>
        /// seconds (from the start too: the players it was made for never came).
        /// </summary>
        void CheckEmpty()
        {
            float limit = NetLaunch.Current.ExitWhenEmpty;
            if (limit <= 0f || _stopping || !_net.IsServer)
                return;
            _emptyFor = Players == 0 ? _emptyFor + Time.unscaledDeltaTime : 0f;
            if (_emptyFor < limit)
                return;
            _stopping = true;
            Debug.Log($"[Net] Empty for {limit:0} s: stopping");
            StartCoroutine(HostedServer.StopAndQuit());
        }

        void Update()
        {
            CheckEmpty();
            if (_lan == null)
                return;
            _lan.Info = new LanDiscovery.ServerInfo
            {
                Port = port, Mode = _mode.Info != null ? _mode.Info.Id : TeamsMode.Id, Map = _map,
                Players = Players, Capacity = Capacity,
            };
            _lan.Poll();
        }

        void OnClientConnected(ulong client)
        {
            if (client == _net.LocalClientId)
                return; // the host's own client: its plane is already coming
            Debug.Log($"[Net] Client {client} connected");
            using var writer = new FastBufferWriter(256, Allocator.Temp);
            writer.WriteValueSafe(_map);
            writer.WriteValueSafe(_mode.Info != null ? _mode.Info.Id : TeamsMode.Id);
            _net.CustomMessagingManager.SendNamedMessage(MapMessage, client, writer);
        }

        void OnReadyMessage(ulong client, FastBufferReader reader)
        {
            int classIndex = -1;
            if (reader.TryBeginRead(sizeof(int)))
                reader.ReadValue(out classIndex);
            FixedString64Bytes skinId = default, trailId = default, explosionId = default, decalId = default;
            if (reader.Position < reader.Length) // older clients send the class only
                reader.ReadValueSafe(out skinId);
            if (reader.Position < reader.Length) // and before trails, the class and skin
                reader.ReadValueSafe(out trailId);
            if (reader.Position < reader.Length) // and before blasts, the class, skin and trail
                reader.ReadValueSafe(out explosionId);
            if (reader.Position < reader.Length) // and before nose art, the class, skin, trail and blast
                reader.ReadValueSafe(out decalId);
            SpawnPlane(client, classIndex, skinId.ToString(), trailId.ToString(), explosionId.ToString(), decalId.ToString());
        }

        /// <param name="classIndex">The class the client asked for; out of range, it takes turns by client.</param>
        /// <param name="skinId">The skin the client has equipped (empty: the default).</param>
        /// <param name="trailId">The smoke trail the client has equipped (empty: none).</param>
        /// <param name="explosionId">The shoot-down blast the client has equipped (empty: the classic one).</param>
        /// <param name="decalId">The nose art the client has equipped (empty: none).</param>
        void SpawnPlane(ulong client, int classIndex = -1, string skinId = null, string trailId = null, string explosionId = null,
            string decalId = null)
        {
            int index = (int)client;
            int team = _match != null ? _match.TeamForNewPilot() : index % TeamCount;
            if (classIndex < 0 || classIndex >= classes.Length)
                classIndex = index % classes.Length;
            int spawnIndex = _mode.IsFreeForAll ? team : index; // a free-for-all's ring has a slot per team
            Pose pose = SpawnPose(team, spawnIndex);
            var go = Instantiate(netPlanePrefab, pose.position, pose.rotation);
            go.GetComponent<NetworkPlane>().Configure(classIndex, team, $"Player {client}", bot: false, spawnIndex: spawnIndex,
                skinId: skinId, trailId: trailId, explosionId: explosionId, decalId: decalId);
            go.GetComponent<NetworkObject>().SpawnWithOwnership(client);
            Debug.Log($"[Net] Spawned a plane for client {client} (team {team}, {classes[classIndex].displayName}, " +
                $"skin {(string.IsNullOrEmpty(skinId) ? PlayerProfile.DefaultSkinId : skinId)}, {ModeName})");
        }

        /// <summary>Server: a bot plane on <paramref name="team"/>, the server's own (see <see cref="NetMatch"/>).</summary>
        public NetworkPlane SpawnBot(int team, int classIndex, int slot, string pilotName)
        {
            int index = _mode.IsFreeForAll ? team : BotSpawnIndex(slot);
            Pose pose = SpawnPose(team, index);
            var go = Instantiate(netPlanePrefab, pose.position, pose.rotation);
            var plane = go.GetComponent<NetworkPlane>();
            plane.Configure(classIndex, team, pilotName, bot: true, spawnIndex: index, botSlot: slot);
            go.GetComponent<NetworkObject>().Spawn();
            return plane;
        }

        /// <summary>A bot's slot on an air-start arena's ring before it exists: behind the players' (one each).</summary>
        static int BotSpawnIndex(int slot) => 6 + slot;

        /// <summary>
        /// Server, the start of play: every plane fresh, as offline. Outside an air-start arena each team files up
        /// on its home runway (<see cref="Airfield.RunwaySpawnSlot"/>), the slowest class (top speed) at the back
        /// (<see cref="SpawnRules.TakeoffOrder"/>), and rolls at full throttle at once; a team with no open home field,
        /// and planes past the file's slots, get the air spawn.
        /// </summary>
        public void LineUpForTakeoff(IReadOnlyList<NetworkPlane> planes)
        {
            var teams = new SortedDictionary<int, List<NetworkPlane>>();
            foreach (var plane in planes)
            {
                if (plane == null || plane.Plane == null)
                    continue;
                if (!teams.TryGetValue(plane.Team, out var list))
                    teams[plane.Team] = list = new List<NetworkPlane>();
                list.Add(plane);
            }
            bool airStart = _arena != null && _arena.AirStart;
            int parked = 0, flying = 0;
            foreach (var (team, list) in teams)
            {
                var home = airStart ? null : Airfield.HomeOf(team);
                if (home == null || !home.IsOpen || home.RunwaySpawn == null)
                {
                    foreach (var plane in list)
                        plane.ServerRespawnNow();
                    flying += list.Count;
                    continue;
                }
                var speeds = new List<float>();
                foreach (var plane in list)
                {
                    var stats = plane.Plane.Stats;
                    speeds.Add(stats != null ? stats.maxSpeed : 0f);
                }
                var order = SpawnRules.TakeoffOrder(speeds);
                for (int slot = 0; slot < order.Count; slot++)
                    list[order[slot]].ServerRespawnNow(slot < Airfield.RunwaySpawnSlots ? home.RunwaySpawnSlot(slot) : null);
                foreach (var plane in list)
                    if (plane.Plane.IsGrounded)
                        parked++;
                    else
                        flying++;
            }
            Debug.Log($"[Net] takeoff: {parked} parked in the takeoff files, {flying} in the air");
        }

        /// <summary>
        /// Where a plane appears in the air, by the same rules as offline (Design/02-Mechanics/flight-model.md#spawning):
        /// in an air-start arena (Ram Royale), the ring slot furthest from the other planes (<paramref name="plane"/>,
        /// once it exists; before, slot <paramref name="index"/>). Coming back from <paramref name="died"/>, the nearest
        /// field its team holds (home, or a captured one); joining, home. There, the first free slot over the field
        /// (<see cref="Airfield.FreeAirSlot"/>). With no home airfield, its team's side of the map,
        /// <see cref="spawnDistance"/> out from the middle and facing it, <see cref="spawnHeight"/> over the ground. The
        /// opening takeoff is <see cref="LineUpForTakeoff"/>'s.
        /// </summary>
        public Pose SpawnPose(int team, int index, PlaneController plane = null, Vector3? died = null)
        {
            if (_arena != null && _arena.AirStart)
            {
                if (plane != null && _arena.TryGetSpawnPose(plane, out var spread))
                    return spread;
                return ArenaRules.RingSlot(_arena.transform.position, _arena.StartRingRadius, _arena.StartAltitude,
                    index % _arena.StartSlots, _arena.StartSlots);
            }
            var field = died is { } fell ? Airfield.NearestFriendly(fell, team) : null;
            if (field == null || field.AirSpawn == null)
                field = Airfield.HomeOf(team);
            if (field != null && field.AirSpawn != null)
                return field.FreeAirSlot(plane);
            var boundary = FlightBoundary.Active;
            Vector3 center = boundary != null ? boundary.Center : Vector3.zero;
            Vector3 side = team == 0 ? Vector3.back : Vector3.forward;
            Vector3 position = center + side * spawnDistance + Vector3.right * ((index / 2 % 6) - 2.5f) * 40f;
            var terrain = Terrain.activeTerrain;
            float ground = terrain != null ? terrain.SampleHeight(position) + terrain.transform.position.y : 0f;
            float height = Mathf.Max(ground, 0f) + spawnHeight;
            if (boundary != null)
                height = Mathf.Min(height, boundary.ceiling - 100f);
            position.y = height;
            return new Pose(position, Quaternion.LookRotation(-side));
        }

        // ---- Client ----

        void OnMapMessage(ulong sender, FastBufferReader reader)
        {
            reader.ReadValueSafe(out string map);
            reader.ReadValueSafe(out string mode);
            _mode = CreateMode(mode);
            StartCoroutine(JoinMap(map));
        }

        IEnumerator JoinMap(string map)
        {
            Status = $"Loading {map}";
            yield return LoadMap(map);
            var skinId = MatchState.Truncate(NetLaunch.EquippedSkin);
            var trailId = MatchState.Truncate(NetLaunch.EquippedTrail);
            var explosionId = MatchState.Truncate(NetLaunch.EquippedExplosion);
            var decalId = MatchState.Truncate(NetLaunch.EquippedDecal);
            using var writer = new FastBufferWriter(sizeof(int) + FastBufferWriter.GetWriteSize(skinId)
                + FastBufferWriter.GetWriteSize(trailId) + FastBufferWriter.GetWriteSize(explosionId)
                + FastBufferWriter.GetWriteSize(decalId), Allocator.Temp);
            writer.WriteValueSafe(NetLaunch.Current.ClassIndex);
            writer.WriteValueSafe(skinId);
            writer.WriteValueSafe(trailId);
            writer.WriteValueSafe(explosionId);
            writer.WriteValueSafe(decalId);
            _net.CustomMessagingManager.SendNamedMessage(ReadyMessage, NetworkManager.ServerClientId, writer);
            Status = $"Connected: {ModeName} on {_map}";
            Debug.Log($"[Net] Loaded {_map}, ready");
        }

        void OnDisconnected(ulong client)
        {
            if (_net.IsServer && client != _net.LocalClientId)
            {
                Debug.Log($"[Net] Client {client} left");
                return;
            }
            IsDisconnected = true;
            Status = $"Disconnected{(string.IsNullOrEmpty(_net.DisconnectReason) ? "" : ": " + _net.DisconnectReason)}";
            Debug.Log($"[Net] {Status}");
        }

        // ---- Planes ----

        /// <summary>
        /// Makes the real plane for a <see cref="NetworkPlane"/>: the usual plane prefab as <paramref name="classIndex"/>
        /// on <paramref name="team"/>, without what isn't networked yet (ejection, its own respawn timer). With
        /// <paramref name="localPilot"/> it gets the player's input and the chase camera; with a <paramref name="botSlot"/>
        /// (the server's bots only), a bot pilot that patrols the map's fight areas by its slot.
        /// </summary>
        public PlaneController CreatePlane(int classIndex, int team, Pose pose, bool localPilot, int botSlot = -1)
        {
            // Built under an inactive parent so the player input can be set up before it wakes.
            var holder = new GameObject("Plane Holder");
            holder.SetActive(false);
            var go = Instantiate(planePrefab, pose.position, pose.rotation, holder.transform);
            foreach (var b in go.GetComponentsInChildren<MonoBehaviour>(true))
                if (b is PlaneEjection or PlaneRespawner)
                    b.enabled = false;
            bool testBot = localPilot && NetLaunch.Current.Autopilot && NetLaunch.Current.Bot;
            if (localPilot && NetLaunch.Current.Autopilot && !testBot)
                go.AddComponent<NetTestPilot>(); // unattended test clients fly a set course
            else if (localPilot)
                go.AddComponent<PlayerFlightInput>().Configure(actions, cameraRig);
            go.transform.SetParent(null, true);
            Destroy(holder);

            var plane = go.GetComponent<PlaneController>();
            plane.Team = team;
            plane.SetStats(classes[Mathf.Clamp(classIndex, 0, classes.Length - 1)]);
            if (localPilot && cameraRig != null)
                cameraRig.SetTarget(plane);
            if (botSlot >= 0)
                AddBotPilot(plane, botSlot);
            else if (testBot)
                AddBotPilot(plane, Mathf.Max(0, (int)_net.LocalClientId - 1)); // client 1 takes the first slot's duty
            return plane;
        }

        /// <summary>
        /// A bot pilot, with its slot's part in the mode (a Banner runner, defender or escort; a Domination lander or
        /// cover), patrolling the fight areas by its slot.
        /// </summary>
        void AddBotPilot(PlaneController plane, int slot)
        {
            plane.gameObject.AddComponent<BotPilot>();
            var brain = plane.gameObject.AddComponent<BotBrain>();
            brain.Difficulty = _match != null ? _match.BotDifficulty : BotDifficulty.Normal;
            brain.RosterSlot = slot;
            brain.BannerRole = BannerPlan.RoleForSlot(slot); // only used while a Capture the Banner match is on
            brain.DominationRole = DominationPlan.RoleForSlot(slot); // ...and these while a Domination match is on
            var home = Airfield.HomeOf(plane.Team);
            brain.SetPatrol(TeamFill.PatrolRoute(FightAreas, home != null ? home.transform.position : plane.Position,
                _mode.IsFreeForAll ? plane.Team : slot));
        }

        /// <summary>
        /// The local plane is in: the flight HUD and (for a player, not a test pilot) the touch controls are made for it,
        /// once; the plane is kept through respawns. Nothing to draw on a headless peer.
        /// </summary>
        void OnLocalPlaneSpawned(NetworkPlane plane)
        {
            LocalPlane = plane;
            if (_hud != null || plane.Plane == null || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return;
            var input = plane.Plane.GetComponent<PlayerFlightInput>();
            _hud = FlightHUD.CreateFor(plane.Plane, input, cameraRig, Camera.main);
            if (touchControls != null && input != null)
            {
                touchControls.Configure(input, plane.Plane.gameObject);
                touchControls.gameObject.SetActive(true);
            }
        }

        /// <summary>The player leaves the match (joined from the menu): disconnect and go back to the main menu.</summary>
        public void Leave()
        {
            Debug.Log("[Net] Leaving the match");
            if (_net.IsListening)
                _net.Shutdown();
            Destroy(gameObject); // the network manager keeps itself across scenes otherwise
            NetLaunch.BackToMenu();
        }
    }
}
