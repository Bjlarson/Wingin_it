using System.Collections;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.InputSystem;
using WingingIt.CameraSystem;
using WingingIt.Flight;
using WingingIt.Input;
using WingingIt.Maps;
using WingingIt.World;

namespace WingingIt.Net
{
    /// <summary>
    /// Runs a network free flight in the <c>NetTest</c> scene: start a dedicated server, a host or a client (from the
    /// command line, <see cref="NetLaunch"/>, or the connect panel), load the map on each side, and give every client
    /// that's ready a <see cref="NetworkPlane"/>. Scene management is off: the server names the map in a message when a
    /// client connects, the client loads it itself and answers "ready", and only then gets its plane. Weapons, abilities
    /// and the match aren't networked yet, so network planes fly without them.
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
        [SerializeField] string defaultMap = "Map_IslandV2";
        [SerializeField] ushort port = 7777;
        [Tooltip("Seconds between a plane dying and the server putting it back.")]
        [SerializeField] float respawnDelay = 3f;
        [Tooltip("How far from the middle of the map each team starts (m).")]
        [SerializeField] float spawnDistance = 600f;
        [Tooltip("Spawn height above the ground below (m), kept under the ceiling.")]
        [SerializeField] float spawnHeight = 300f;

        NetworkManager _net;
        string _map;

        public static NetSession Instance { get; private set; }

        public NetLaunch.Mode Mode { get; private set; }
        public string Status { get; private set; } = "Not connected";
        public float RespawnDelay => respawnDelay;
        public NetworkManager Network => _net;
        /// <summary>The plane this instance flies (client or host), once it has one.</summary>
        public NetworkPlane LocalPlane { get; private set; }

        public void Configure(GameObject netPlane, GameObject plane, FlightStats[] planeClasses, InputActionAsset inputActions,
            FlightCameraRig rig, MapLoader loader)
        {
            netPlanePrefab = netPlane;
            planePrefab = plane;
            classes = planeClasses;
            actions = inputActions;
            cameraRig = rig;
            mapLoader = loader;
        }

        void Awake()
        {
            Instance = this;
            Time.timeScale = 1f; // the main menu freezes time while it's up; a network match never does
            Application.runInBackground = true; // an unfocused window must keep stepping, or its plane stalls
            _net = GetComponent<NetworkManager>();
            var config = _net.NetworkConfig;
            config.NetworkTransport = GetComponent<UnityTransport>();
            config.EnableSceneManagement = false;
            config.TickRate = (uint)Mathf.RoundToInt(1f / Time.fixedDeltaTime); // send on the physics step's beat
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
            if (Instance == this)
                Instance = null;
        }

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
            Status = $"Connecting to {address}:{port}";
            GetComponent<UnityTransport>().SetConnectionData(address, port);
            _net.OnClientDisconnectCallback += OnDisconnected;
            if (!_net.StartClient())
            {
                Status = "Couldn't start the client";
                return;
            }
            _net.CustomMessagingManager.RegisterNamedMessageHandler(MapMessage, OnMapMessage);
        }

        IEnumerator Serve(string map, bool host)
        {
            Mode = host ? NetLaunch.Mode.Host : NetLaunch.Mode.Server;
            if (!host)
                Application.targetFrameRate = 60; // a headless server would otherwise spin as fast as it can
            Status = "Loading map";
            yield return LoadMap(map);
            GetComponent<UnityTransport>().SetConnectionData("0.0.0.0", port);
            _net.OnClientConnectedCallback += OnClientConnected;
            _net.OnClientDisconnectCallback += OnDisconnected;
            if (!(host ? _net.StartHost() : _net.StartServer()))
            {
                Status = $"Couldn't listen on port {port}";
                yield break;
            }
            _net.CustomMessagingManager.RegisterNamedMessageHandler(ReadyMessage, (client, _) => SpawnPlane(client));
            Status = $"{(host ? "Hosting" : "Serving")} {_map} on port {port}";
            Debug.Log($"[Net] {Status}");
            if (host)
                SpawnPlane(_net.LocalClientId);
        }

        IEnumerator LoadMap(string map)
        {
            _map = string.IsNullOrEmpty(map) ? defaultMap : map;
            yield return mapLoader.Load(_map, null);
        }

        // ---- Server ----

        void OnClientConnected(ulong client)
        {
            if (client == _net.LocalClientId)
                return; // the host's own client: its plane is already coming
            Debug.Log($"[Net] Client {client} connected");
            using var writer = new FastBufferWriter(128, Allocator.Temp);
            writer.WriteValueSafe(_map);
            _net.CustomMessagingManager.SendNamedMessage(MapMessage, client, writer);
        }

        void SpawnPlane(ulong client)
        {
            int index = (int)client;
            int team = index % 2;
            Pose pose = SpawnPose(team, index);
            var go = Instantiate(netPlanePrefab, pose.position, pose.rotation);
            go.GetComponent<NetworkPlane>().Configure(index % classes.Length, team);
            go.GetComponent<NetworkObject>().SpawnWithOwnership(client);
            Debug.Log($"[Net] Spawned a plane for client {client} (team {team}, {classes[index % classes.Length].displayName})");
        }

        /// <summary>
        /// Where a plane starts: its team's side of the map, <see cref="spawnDistance"/> out from the middle and facing
        /// it, a few planes' widths apart by <paramref name="index"/>, <see cref="spawnHeight"/> over the ground.
        /// </summary>
        public Pose SpawnPose(int team, int index)
        {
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
            StartCoroutine(JoinMap(map));
        }

        IEnumerator JoinMap(string map)
        {
            Status = $"Loading {map}";
            yield return LoadMap(map);
            using var writer = new FastBufferWriter(8, Allocator.Temp);
            _net.CustomMessagingManager.SendNamedMessage(ReadyMessage, NetworkManager.ServerClientId, writer);
            Status = $"Connected: {_map}";
            Debug.Log($"[Net] Loaded {_map}, ready");
        }

        void OnDisconnected(ulong client)
        {
            if (_net.IsServer && client != _net.LocalClientId)
            {
                Debug.Log($"[Net] Client {client} left");
                return;
            }
            Status = $"Disconnected{(string.IsNullOrEmpty(_net.DisconnectReason) ? "" : ": " + _net.DisconnectReason)}";
            Debug.Log($"[Net] {Status}");
        }

        // ---- Planes ----

        /// <summary>
        /// Makes the real plane for a <see cref="NetworkPlane"/>: the usual plane prefab as <paramref name="classIndex"/>
        /// on <paramref name="team"/>, without what isn't networked yet (weapons, abilities, ejection, its own respawn
        /// timer). With <paramref name="localPilot"/> it gets the player's input and the chase camera.
        /// </summary>
        public PlaneController CreatePlane(int classIndex, int team, Pose pose, bool localPilot)
        {
            // Built under an inactive parent so the player input can be set up before it wakes.
            var holder = new GameObject("Plane Holder");
            holder.SetActive(false);
            var go = Instantiate(planePrefab, pose.position, pose.rotation, holder.transform);
            foreach (var b in go.GetComponentsInChildren<MonoBehaviour>(true))
                if (b is PlaneGuns or PlaneRockets or PlaneMissiles or PlaneBombs or PlaneAbility or PlaneEjection or PlaneRespawner)
                    b.enabled = false;
            if (localPilot && NetLaunch.Current.Autopilot)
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
            return plane;
        }

        void OnLocalPlaneSpawned(NetworkPlane plane) => LocalPlane = plane;
    }
}
