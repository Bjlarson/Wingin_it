using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Effects;
using WingingIt.Flight;
using WingingIt.Profile;

namespace WingingIt.Net
{
    /// <summary>
    /// One player's plane in a network match. The network object itself is tiny; on spawn it makes the real plane
    /// (<see cref="NetSession.CreatePlane"/>) and drives it by its <see cref="SimRole"/>:
    /// <list type="bullet">
    /// <item>On the server the plane is the real one (<see cref="SimRole.Authority"/>): each step flies the owner's next
    /// queued input (<see cref="ServerInputQueue"/>), and every <see cref="SendInterval"/> steps a
    /// <see cref="PlaneSnapshot"/> goes to every client. Deaths, respawns, hits and damage happen here only; each hit is
    /// sent on to the clients (<see cref="WeaponHit"/>) for a bullet's spark and the shooter's hit marker, and every
    /// rocket, missile and bomb launch, blast and missile loss too (<see cref="OrdnanceMessage"/>). Bullets and rockets
    /// are tested against other planes where their pilot saw them (lag compensation: this is the plane's
    /// <see cref="IHitRewind"/>), from a short history of every plane's pose.</item>
    /// <item>On the owning client it's <see cref="SimRole.Predicted"/>: each step numbers the input, sends it, and flies
    /// on it at once. A snapshot that disagrees with what the prediction reached for the input it acknowledges puts the
    /// server's state back and replays the inputs after it (<see cref="InputHistory"/>); the model and camera glide
    /// across the difference (<see cref="CorrectionSmoother"/>).</item>
    /// <item>On every other client it's <see cref="SimRole.Interpolated"/>: drawn a little in the past between two
    /// snapshots (<see cref="SnapshotBuffer"/>, <see cref="RenderClock"/>). Its launches and blasts wait for that same
    /// delayed clock (<see cref="TimedQueue{T}"/>), so they line up with the plane as drawn.</item>
    /// </list>
    /// On both kinds of client the parts' HP, the guns, the ammo and the missile lock follow the snapshots
    /// (<see cref="PlaneHealth.ApplyServerHealth"/>, <see cref="PlaneGuns.ApplyServerState"/>, <see cref="IOrdnance"/>),
    /// and everything fired is only for show. The ability rides in the flight state: the owner predicts it from its own
    /// input like the flight, someone else's shows what the server's is doing, and only the server's heals, shields or
    /// shakes off missiles. The owner fires its guns, rockets and bombs from its own input at once, and
    /// corrects its rockets' and bombs' ammo by however far the server's differs from its prediction.
    /// A host's own plane is the server's, so it flies straight from the player's input with nothing to predict.
    /// A bot (<see cref="IsBot"/>) is the server's own plane too: its <see cref="Bots.BotBrain"/> flies it there, and every
    /// client draws it like anyone else's.
    /// </summary>
    [DefaultExecutionOrder(-5)] // after a bot pilot sets its input (-10), before the plane steps (0) on the input sent here
    public class NetworkPlane : NetworkBehaviour, IHitRewind
    {
        /// <summary>Physics steps between snapshots: 2 at 50 Hz is 25 a second.</summary>
        public const int SendInterval = 2;
        /// <summary>A prediction this close to the server's state (m, deg, m/s) is left alone.</summary>
        const float PositionTolerance = 0.05f, AngleTolerance = 0.5f, SpeedTolerance = 0.1f;

        readonly NetworkVariable<byte> _classIndex = new();
        readonly NetworkVariable<byte> _team = new();
        readonly NetworkVariable<bool> _isBot = new();
        readonly NetworkVariable<FixedString64Bytes> _pilotName = new();
        readonly NetworkVariable<FixedString64Bytes> _skinId = new();
        readonly NetworkVariable<FixedString64Bytes> _trailId = new();
        readonly NetworkVariable<FixedString64Bytes> _explosionId = new();
        readonly NetworkVariable<FixedString64Bytes> _decalId = new();
        static readonly Dictionary<PlaneController, NetworkPlane> s_byPlane = new();

        const int WeaponCount = 4;

        PlaneHealth _health;
        PlaneGuns _guns;
        PlaneRockets _rockets;
        PlaneMissiles _missiles;
        PlaneBombs _bombs;
        PlaneAbility _ability;
        /// <summary>The rockets, missiles and bombs, by <see cref="WeaponKind"/> (null: none, and the guns).</summary>
        readonly IOrdnance[] _ordnance = new IOrdnance[WeaponCount];
        readonly float[] _fractions = new float[PlanePart.TypeCount];

        // Server
        readonly ServerInputQueue _queue = new();
        readonly SnapshotBuffer _past = new(LagCompensation.MaxRewind + 0.2);
        ushort _life;
        int _step;
        int _spawnIndex;
        int _botSlot = -1;
        Coroutine _respawning;
        readonly ViewTimeLog _viewTimes = new();

        // Owning client
        readonly InputHistory _history = new();
        uint _seq;
        PlaneSnapshot _latest;
        bool _hasLatest;
        readonly CorrectionSmoother _smoother = new();
        Vector3 _lastTransform, _lastRender;
        bool _hasLastPose;
        float _rawPop, _drawnPop;

        // Other clients
        readonly SnapshotBuffer _buffer = new();
        readonly RenderClock _clock = new();
        readonly TimedQueue<OrdnanceMessage> _events = new();
        double _newestSnapshot;
        ushort _knownLife;
        /// <summary>The server time other planes were last drawn at here, which inputs report for lag compensation.</summary>
        static double s_viewTime;

        /// <summary>Raised on the client (or host) that owns the plane, once it exists.</summary>
        public static event Action<NetworkPlane> LocalPlaneSpawned;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            LocalPlaneSpawned = null;
            s_byPlane.Clear();
            s_viewTime = 0;
        }

        public PlaneController Plane { get; private set; }
        public int ClassIndex => _classIndex.Value;
        public int Team => _team.Value;
        /// <summary>Flown by the server's bot pilot, not a player.</summary>
        public bool IsBot => _isBot.Value;
        /// <summary>What the scoreboard and kill feed call it, e.g. "Player 2" or "Bot 1-3 (Fighter)".</summary>
        public string PilotName => _pilotName.Value.ToString();
        /// <summary>
        /// The skin its pilot equipped (an id from <see cref="SkinCatalog"/>). Passed on as sent: a skin this build lacks
        /// draws as the default (<see cref="PlaneVisuals.SkinId"/>).
        /// </summary>
        public string SkinId => _skinId.Value.ToString();

        /// <summary>The smoke trail its pilot equipped (an id from <see cref="TrailCatalog"/>); one this build lacks flies none.</summary>
        public string TrailId => _trailId.Value.ToString();

        /// <summary>The shoot-down blast its pilot equipped (an id from <see cref="ExplosionCatalog"/>); one this build lacks blows up the usual way.</summary>
        public string ExplosionId => _explosionId.Value.ToString();

        /// <summary>The nose art its pilot equipped (an id from <see cref="DecalCatalog"/>); one this build lacks wears none.</summary>
        public string DecalId => _decalId.Value.ToString();

        /// <summary>Every network plane spawned here.</summary>
        public static IEnumerable<NetworkPlane> All => s_byPlane.Values;

        /// <summary>The network plane that made <paramref name="plane"/>, or null.</summary>
        public static NetworkPlane Of(PlaneController plane) =>
            plane != null && s_byPlane.TryGetValue(plane, out var net) ? net : null;

        // What the owner's prediction has had to correct, for the stats overlay and the test logs.
        /// <summary>
        /// Seconds from sending an input to the snapshot that acknowledges it (smoothed): the round trip plus the
        /// server's input buffer and snapshot wait, so what the prediction has to cover.
        /// </summary>
        public float InputDelay { get; private set; }
        public int Corrections { get; private set; }
        public int Snapshots { get; private set; }
        public float LastCorrection { get; private set; }
        public float MaxCorrection { get; private set; }
        public float TotalCorrection { get; private set; }
        public int ServerQueued => _queue.Queued;
        public int ServerStarved => _queue.Starved;
        public int ServerDropped => _queue.Dropped;
        public int PendingInputs => _history.Count;
        /// <summary>Server: how far back (s) this plane's bullets test the others, for the input flown last.</summary>
        public float RewindSeconds { get; private set; }

        // Guns, for the test logs.
        public int ShotsFired { get; private set; }
        /// <summary>Server: hits this plane's bullets did, and the damage they dealt.</summary>
        public int HitsDealt { get; private set; }
        public float DamageDealt { get; private set; }
        /// <summary>Owning client: the server's reports of our hits, and their damage.</summary>
        public int HitsConfirmed { get; private set; }
        public float DamageConfirmed { get; private set; }
        /// <summary>
        /// Aim, for the test logs: per round fired with an enemy within <see cref="AimRange"/>, how close its path comes to
        /// that enemy (m, both flying straight on). The owning client measures against the enemy as drawn there; the
        /// server against it rewound (what lag compensation tests) and as it is now. If the rewind is right, the client's
        /// and the rewound averages agree.
        /// </summary>
        public AimStats AimSeen, AimRewound, AimNow;

        public struct AimStats
        {
            public int Rounds;
            public float MissTotal;
            /// <summary>Rounds whose path comes within <see cref="AimClose"/> of the enemy's middle.</summary>
            public int Close;
            public float MeanMiss => Rounds > 0 ? MissTotal / Rounds : 0f;

            public void Add(float miss)
            {
                Rounds++;
                MissTotal += miss;
                if (miss < AimClose)
                    Close++;
            }
        }

        const float AimRange = 800f, AimClose = 5f;

        // Rockets, missiles and bombs, for the test logs, by WeaponKind.
        /// <summary>
        /// Launches and blasts: on the server, the ones that happened; on a client, the server's that were shown here
        /// (all of someone else's; of our own, only the missiles: our rockets and bombs are fired here).
        /// </summary>
        public readonly int[] Launched = new int[WeaponCount], Blasts = new int[WeaponCount];
        /// <summary>Server: the hits and damage dealt. Owning client: the server's reports of them.</summary>
        public readonly int[] OrdnanceHits = new int[WeaponCount];
        public readonly float[] OrdnanceDamage = new float[WeaponCount];

        /// <summary>
        /// Times the ability started, for the test logs: on the server, for real; on the owner, as predicted (a
        /// correction doesn't count again); on other clients, as the snapshots showed it.
        /// </summary>
        public int AbilityUses { get; private set; }
        public PlaneAbility Ability => _ability;

        public PlaneGuns Guns => _guns;
        public PlaneHealth Health => _health;
        public PlaneRockets Rockets => _rockets;
        public PlaneMissiles Missiles => _missiles;
        public PlaneBombs Bombs => _bombs;

        /// <summary>
        /// The biggest frame-to-frame jump (m, beyond what the plane's velocity moved it) since the last call: of the
        /// transform, which takes each correction whole, and of the drawn pose, which glides. How well the smoothing hides
        /// corrections, for the test logs.
        /// </summary>
        public void TakePops(out float transformPop, out float drawnPop)
        {
            transformPop = _rawPop;
            drawnPop = _drawnPop;
            _rawPop = _drawnPop = 0f;
        }

        /// <summary>
        /// Server only, before spawning: which class and team the plane flies as, its pilot's name, whether a bot flies
        /// it, and its place among its team's spawn points (<see cref="NetSession.SpawnPose"/>). A bot's
        /// <paramref name="botSlot"/> is its place in its team's roster: its part in the mode (BotBrain.RosterSlot).
        /// <paramref name="skinId"/>, <paramref name="trailId"/>, <paramref name="explosionId"/> and <paramref name="decalId"/>
        /// are the pilot's equipped skin, trail, blast and nose art (null: the defaults).
        /// </summary>
        public void Configure(int classIndex, int team, string pilotName, bool bot, int spawnIndex, int botSlot = -1,
            string skinId = null, string trailId = null, string explosionId = null, string decalId = null)
        {
            _classIndex.Value = (byte)classIndex;
            _team.Value = (byte)team;
            _pilotName.Value = MatchState.Truncate(pilotName);
            _skinId.Value = MatchState.Truncate(string.IsNullOrEmpty(skinId) ? PlayerProfile.DefaultSkinId : skinId);
            _trailId.Value = MatchState.Truncate(string.IsNullOrEmpty(trailId) ? PlayerProfile.NoTrailId : trailId);
            _explosionId.Value = MatchState.Truncate(string.IsNullOrEmpty(explosionId) ? PlayerProfile.DefaultExplosionId : explosionId);
            _decalId.Value = MatchState.Truncate(string.IsNullOrEmpty(decalId) ? PlayerProfile.NoDecalId : decalId);
            _isBot.Value = bot;
            _spawnIndex = spawnIndex;
            _botSlot = bot ? Mathf.Max(0, botSlot) : -1;
        }

        public override void OnNetworkSpawn()
        {
            var session = NetSession.Instance;
            bool pilot = IsOwner && !IsBot;
            Plane = session.CreatePlane(ClassIndex, Team, new Pose(transform.position, transform.rotation), pilot,
                IsServer && IsBot ? _botSlot : -1);
            Plane.name = $"{PilotName}{(pilot ? " (you)" : "")}";
            Plane.Role = IsServer ? SimRole.Authority : IsOwner ? SimRole.Predicted : SimRole.Interpolated;
            if (Plane.TryGetComponent(out PlaneVisuals visuals))
            {
                visuals.IsOwnPlane = pilot;
                visuals.SkinId = SkinId;
                visuals.TrailId = TrailId;
                visuals.ExplosionId = ExplosionId;
                visuals.DecalId = DecalId;
            }
            if (!IsBot)
                Debug.Log($"[Net] {PilotName}'s plane here: {Plane.Stats.displayName}, skin {SkinId}" +
                    (visuals != null ? $" (drawn as {SkinCatalog.Current.Resolve(visuals.DrawnSkinId).id})" : "") +
                    $", nose art {DecalCatalog.Current.Resolve(DecalId).id}, trail {TrailCatalog.Current.Resolve(TrailId).id}" +
                    $", blast {ExplosionCatalog.Current.Resolve(ExplosionId).id}");
            _health = Plane.GetComponent<PlaneHealth>();
            _guns = Plane.GetComponent<PlaneGuns>();
            s_byPlane[Plane] = this;
            if (_guns != null)
            {
                _guns.Fired += OnFired;
                if (IsServer)
                {
                    _guns.HitPlane += (_, target, info) => OnServerHit(WeaponKind.Guns, target, info);
                    _guns.Rewind = this;
                }
            }
            if (Plane.TryGetComponent(out _rockets))
            {
                _ordnance[(int)WeaponKind.Rockets] = _rockets;
                if (IsServer)
                {
                    _rockets.HitPlane += (_, target, info) => OnServerHit(WeaponKind.Rockets, target, info);
                    _rockets.Rewind = this;
                }
            }
            if (Plane.TryGetComponent(out _missiles))
            {
                _ordnance[(int)WeaponKind.Missiles] = _missiles;
                if (IsServer)
                    _missiles.HitPlane += (_, target, info) => OnServerHit(WeaponKind.Missiles, target, info);
            }
            if (Plane.TryGetComponent(out _bombs))
            {
                _ordnance[(int)WeaponKind.Bombs] = _bombs;
                if (IsServer)
                    _bombs.HitPlane += (_, target, info) => OnServerHit(WeaponKind.Bombs, target, info);
            }
            if (Plane.TryGetComponent(out _ability))
                _ability.Activated += _ => AbilityUses++;
            if (IsServer)
                foreach (var weapon in _ordnance)
                    if (weapon != null)
                        weapon.Broadcast += e => OnServerOrdnance(weapon, e);
            if (IsServer)
            {
                Plane.Crashed += OnServerCrashed;
                _life = 1;
                Plane.Respawn(transform.position, transform.rotation);
            }
            session.OnSpawned(Plane); // the mode's limits, on every peer alike
            if (pilot)
                LocalPlaneSpawned?.Invoke(this);
        }

        public override void OnNetworkDespawn()
        {
            if (Plane == null)
                return;
            s_byPlane.Remove(Plane);
            Destroy(Plane.gameObject);
        }

        void OnFired(PlaneGuns guns)
        {
            ShotsFired++;
            if (IsServer ? IsOwnedByServer : !IsOwner)
                return;
            // The round leaves along the nose at the guns' speed plus ours (muzzle offset and spread left out, as on both sides).
            Vector3 from = Plane.Position, velocity = Plane.Rotation * Vector3.forward * guns.Stats.bulletSpeed + Plane.Velocity;
            float lifetime = guns.Stats.bulletLifetime;
            PlaneController enemy = null;
            NetworkPlane enemyNet = null;
            float nearest = AimRange;
            foreach (var (plane, net) in s_byPlane)
            {
                float d = Vector3.Distance(plane.Position, from);
                if (plane != Plane && plane.IsAlive && plane.Team != Plane.Team && d < nearest)
                {
                    nearest = d;
                    enemy = plane;
                    enemyNet = net;
                }
            }
            if (enemy == null)
                return;
            if (!IsServer)
            {
                AimSeen.Add(Ballistics.ClosestApproach(enemy.transform.position - from, enemy.Velocity - velocity, lifetime));
                return;
            }
            AimNow.Add(Ballistics.ClosestApproach(enemy.HitboxPose.position - from, enemy.Velocity - velocity, lifetime));
            if (enemyNet._past.Sample(Time.fixedTimeAsDouble - RewindSeconds, out var then, out _, out var state))
                AimRewound.Add(Ballistics.ClosestApproach(then - from, state.Velocity - velocity, lifetime));
        }

        void FixedUpdate()
        {
            if (Plane == null || !IsSpawned)
                return;
            if (IsServer)
                ServerStep();
            else if (IsOwner)
                OwnerStep(Time.fixedDeltaTime);
        }

        void Update()
        {
            if (Plane == null || !IsSpawned || IsServer)
                return;
            if (IsOwner)
            {
                FadeCorrection(Time.deltaTime);
                MeasurePops(Time.deltaTime);
            }
            else
                ShowRemote(Time.unscaledDeltaTime);
        }

        // ---- Server ----

        void ServerStep()
        {
            // The plane's state right now is the result of the last step, which flew input LastUsedSeq. It's also where
            // its hitboxes are all this step, so what the history keeps for this moment.
            double now = Time.fixedTimeAsDouble;
            var state = Plane.CaptureState();
            if (Plane.IsAlive)
                _past.Add(now, state);
            if (++_step % SendInterval == 0)
                SnapshotRpc(new PlaneSnapshot
                {
                    ServerTime = now,
                    AckSeq = _queue.LastUsedSeq,
                    Life = _life,
                    Alive = Plane.IsAlive,
                    DeathCause = Plane.LastDeathCause,
                    State = state,
                    Health = _health != null ? PackedHealth.From(_health) : default,
                    Guns = PackedGuns.From(_guns),
                    Ordnance = PackOrdnance(),
                    CarryingBanner = Plane.CarryingBanner,
                });
            if (IsOwnedByServer) // a host's own plane takes the player's input directly, and sees the others as they are
                return;
            Plane.SetInput(_queue.Next().Unpack());
            RewindSeconds = !NetLaunch.Current.NoLagComp && _viewTimes.TryGet(_queue.LastUsedSeq, Time.fixedDeltaTime, out double seenAt)
                ? LagCompensation.RewindFor(now, seenAt) : 0f;
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable, InvokePermission = RpcInvokePermission.Owner)]
        void InputRpc(InputPacket packet)
        {
            _queue.Add(packet.LastSeq, packet.Inputs);
            _viewTimes.Add(packet.LastSeq, packet.ViewTime);
        }

        // IHitRewind: this plane's bullets, tested against the others where its pilot saw them.

        bool IHitRewind.Rewinds(PlaneController plane) =>
            RewindSeconds > 0f && plane != Plane && s_byPlane.ContainsKey(plane);

        void IHitRewind.Gather(Vector3 from, Vector3 to, float reach, List<RewoundPlane> into)
        {
            if (RewindSeconds <= 0f)
                return;
            double then = Time.fixedTimeAsDouble - RewindSeconds;
            foreach (var (plane, net) in s_byPlane)
            {
                if (plane == Plane || !plane.IsAlive)
                    continue;
                var now = plane.HitboxPose;
                var past = net._past.Sample(then, out var position, out var rotation, out _) ? new Pose(position, rotation) : now;
                if (HitRewind.DistanceToSegment(past.position, from, to) <= reach)
                    into.Add(new RewoundPlane { Plane = plane, Then = past, Now = now });
            }
        }

        void OnServerCrashed(PlaneController plane, Vector3 point) => _respawning = StartCoroutine(RespawnLater());

        void OnServerHit(WeaponKind weapon, PlaneHealth target, PartDamageInfo info)
        {
            if (weapon == WeaponKind.Guns)
            {
                HitsDealt++;
                DamageDealt += info.Amount;
            }
            else
            {
                OrdnanceHits[(int)weapon]++;
                OrdnanceDamage[(int)weapon] += info.Amount;
            }
            if (!s_byPlane.TryGetValue(target.Plane, out var victim))
                return;
            var hitboxes = target.Plane.HitboxPose; // where the point is: the simulation has already stepped on
            WeaponHitRpc(new WeaponHit
            {
                Weapon = weapon,
                Target = victim.NetworkObjectId,
                Part = (byte)info.Part.partType,
                LocalPoint = Quaternion.Inverse(hitboxes.rotation) * (info.Point - hitboxes.position),
                Damage = info.Amount,
            });
        }

        /// <summary>
        /// One of this plane's weapons damaged <see cref="WeaponHit.Target"/> on the server: a bullet's spark where that
        /// plane is drawn here (a rocket's, missile's or bomb's blast comes on its own), and the hit marker if it was ours.
        /// </summary>
        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        void WeaponHitRpc(WeaponHit hit)
        {
            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(hit.Target, out var obj)
                || !obj.TryGetComponent(out NetworkPlane victim) || victim.Plane == null)
                return;
            var target = victim.Plane;
            Vector3 point = target.RenderPosition + target.RenderRotation * hit.LocalPoint;
            bool gun = hit.Weapon == WeaponKind.Guns;
            if (gun && !target.IsAlive)
                return;
            if (gun)
                Vfx.Play(VfxKind.BulletHitPlane, point);
            if (!IsOwner || victim._health == null)
                return;
            var part = victim._health.GetPart((PlanePartType)Mathf.Min(hit.Part, PlanePart.TypeCount - 1));
            var info = new PartDamageInfo(part, hit.Damage, point, Plane);
            if (gun && _guns != null)
            {
                HitsConfirmed++;
                DamageConfirmed += hit.Damage;
                _guns.ReportServerHit(victim._health, info);
            }
            else if (!gun && Ordnance(hit.Weapon) is { } weapon)
            {
                OrdnanceHits[(int)hit.Weapon]++;
                OrdnanceDamage[(int)hit.Weapon] += hit.Damage;
                weapon.ReportServerHit(victim._health, info);
            }
        }

        IOrdnance Ordnance(WeaponKind kind) => (int)kind < WeaponCount ? _ordnance[(int)kind] : null;

        /// <summary>The ammo and the missile lock, for a snapshot.</summary>
        PackedOrdnance PackOrdnance()
        {
            NetworkPlane locked = null;
            if (_missiles != null && _missiles.LockTarget != null)
                s_byPlane.TryGetValue(_missiles.LockTarget, out locked);
            return PackedOrdnance.Pack(_rockets != null ? _rockets.Ammo : 0, _missiles != null ? _missiles.Ammo : 0,
                _bombs != null ? _bombs.Ammo : 0, locked != null ? locked.NetworkObjectId : 0,
                locked != null ? _missiles.LockProgress : 0f, locked != null);
        }

        /// <summary>A launch, blast or loss of one of this plane's rockets, missiles or bombs: sent to every client.</summary>
        void OnServerOrdnance(IOrdnance weapon, OrdnanceEvent e)
        {
            int k = (int)weapon.Kind;
            if (e.Kind == OrdnanceEventKind.Launch)
                Launched[k]++;
            else if (e.Kind == OrdnanceEventKind.Blast)
                Blasts[k]++;
            var message = new OrdnanceMessage
            {
                Weapon = weapon.Kind,
                Kind = e.Kind,
                Number = (ushort)e.Number,
                // It happened after this step's flight, which the next snapshot carries, under the next step's time.
                ServerTime = Time.fixedTimeAsDouble + Time.fixedDeltaTime,
                Point = e.Point,
                Velocity = e.Velocity,
                Surface = e.Surface,
                Ground = e.Ground,
            };
            if (e.Plane != null && s_byPlane.TryGetValue(e.Plane, out var other))
            {
                message.Plane = other.NetworkObjectId;
                var hitboxes = e.Plane.HitboxPose;
                message.LocalPoint = Quaternion.Inverse(hitboxes.rotation) * (e.Point - hitboxes.position);
            }
            OrdnanceRpc(message);
        }

        /// <summary>
        /// The server's launch, blast or loss of one of this plane's rockets, missiles or bombs. Our own are shown at
        /// once (rockets and bombs ignore it: they were fired here); someone else's wait until the plane is drawn at
        /// the moment it happened.
        /// </summary>
        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Reliable)]
        void OrdnanceRpc(OrdnanceMessage message)
        {
            if (Plane == null)
                return;
            if (IsOwner)
                ShowOrdnance(message, InputDelay); // it happened on the server about one input delay behind our prediction
            else
                _events.Add(message.ServerTime, message);
        }

        void ShowOrdnance(in OrdnanceMessage m, float age)
        {
            var weapon = Ordnance(m.Weapon);
            if (weapon == null)
                return;
            PlaneController plane = null;
            if (m.Plane != 0 && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(m.Plane, out var obj)
                && obj.TryGetComponent(out NetworkPlane other) && other.Plane != null)
                plane = other.Plane;
            Vector3 point = m.Point;
            if (m.Kind == OrdnanceEventKind.Blast && plane != null && plane.IsAlive)
                point = plane.RenderPosition + plane.RenderRotation * m.LocalPoint; // beside the plane as drawn here
            if (!IsOwner || !weapon.PredictsLaunches)
            {
                if (m.Kind == OrdnanceEventKind.Launch)
                    Launched[(int)m.Weapon]++;
                else if (m.Kind == OrdnanceEventKind.Blast)
                    Blasts[(int)m.Weapon]++;
            }
            weapon.ShowServerEvent(new OrdnanceEvent
            {
                Kind = m.Kind,
                Number = m.Number,
                Point = point,
                Velocity = m.Velocity,
                Plane = plane,
                Surface = m.Surface,
                Ground = m.Ground,
            }, Mathf.Max(0f, age));
        }

        IEnumerator RespawnLater()
        {
            yield return new WaitForSeconds(NetSession.Instance.RespawnDelay);
            _respawning = null;
            var match = NetSession.Instance.Match;
            if (Plane != null && (match == null || match.CanRespawn(Plane)))
                ServerRespawn(); // out of lives: down until the next round puts everyone back (ServerRespawnIfDown)
        }

        /// <summary>Server: a plane that's down and not about to come back (out of lives) is put back now.</summary>
        public void ServerRespawnIfDown()
        {
            if (IsServer && Plane != null && !Plane.IsAlive && _respawning == null)
                ServerRespawn();
        }

        /// <summary>
        /// Server: a fresh plane now, dead or alive (the start of play): parked at <paramref name="takeoffSlot"/> and
        /// rolling at full throttle (<see cref="PlaneController.StartTakeoffRoll"/>), or at its air spawn without one.
        /// Ends a respawn wait.
        /// </summary>
        public void ServerRespawnNow(Pose? takeoffSlot = null)
        {
            if (!IsServer || Plane == null)
                return;
            if (_respawning != null)
                StopCoroutine(_respawning);
            _respawning = null;
            ServerRespawn(takeoffSlot);
        }

        void ServerRespawn(Pose? takeoffSlot = null)
        {
            var session = NetSession.Instance;
            if (takeoffSlot is { } slot)
            {
                Plane.SpawnOnGround(slot.position, slot.rotation);
                Plane.StartTakeoffRoll();
            }
            else
            {
                // Back at the nearest field its team holds to where it went down (home, or a captured one).
                Pose pose = session.SpawnPose(Team, _spawnIndex, Plane, !Plane.IsAlive ? Plane.Position : null);
                Plane.Respawn(pose.position, pose.rotation);
            }
            session.OnSpawned(Plane);
            _past.Clear(); // nobody can be shooting at where the last life flew
            _life++;
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        void SnapshotRpc(PlaneSnapshot snapshot)
        {
            if (Plane == null)
                return;
            Snapshots++;
            _newestSnapshot = Math.Max(_newestSnapshot, snapshot.ServerTime);
            if (IsOwner)
            {
                // Only the newest matters; the next step reconciles with it.
                if (!_hasLatest || snapshot.ServerTime > _latest.ServerTime)
                {
                    _latest = snapshot;
                    _hasLatest = true;
                }
                return;
            }
            if (FollowLife(snapshot))
                _buffer.Clear();
            if (snapshot.Alive)
                _buffer.Add(snapshot.ServerTime, snapshot.State);
            ApplyCombat(snapshot); // as it arrives, so a little ahead of the drawn pose
        }

        // ---- Owning client ----

        void OwnerStep(float dt)
        {
            FlightInput live = Plane.CurrentInput;
            if (_seq > 0 && Plane.IsAlive)
                _history.SetPredicted(_seq, Plane.CaptureState(), PackOrdnance()); // where the last step's input took us

            if (_hasLatest)
            {
                _hasLatest = false;
                Reconcile(_latest, dt);
            }

            if (!Plane.IsAlive)
            {
                _history.Clear();
                _smoother.Clear();
                _hasLastPose = false;
                return;
            }

            // Fly on exactly what the server will get.
            var packed = PackedInput.Pack(live);
            Plane.SetInput(packed.Unpack());
            _history.Add(++_seq, packed, Time.realtimeSinceStartupAsDouble);
            InputRpc(new InputPacket { LastSeq = _seq, ViewTime = s_viewTime, Inputs = _history.Newest(InputPacket.Redundancy) });
        }

        void Reconcile(in PlaneSnapshot s, float dt)
        {
            if (FollowLife(s))
            {
                _history.Clear(); // a new life: nothing flown before it counts
                _smoother.Clear();
                _hasLastPose = false;
                ApplyCombat(s);
                return;
            }
            if (!s.Alive || !Plane.IsAlive)
                return;
            ApplyCombat(s); // first, so the replay flies with the parts the server says we have

            bool known = _history.TryGet(s.AckSeq, out var entry);
            if (known)
            {
                float delay = (float)(Time.realtimeSinceStartupAsDouble - entry.SentAt);
                InputDelay = InputDelay > 0f ? Mathf.Lerp(InputDelay, delay, 0.1f) : delay;
            }
            bool agrees = known && entry.HasPredicted
                && PlaneState.Matches(entry.Predicted, s.State, PositionTolerance, AngleTolerance, SpeedTolerance);
            _history.Acknowledge(s.AckSeq);
            if (agrees)
                return;

            Vector3 before = Plane.Position;
            Quaternion beforeRotation = Plane.Rotation;
            FlightInput live = Plane.CurrentInput;
            Plane.RestoreState(s.State);
            var pending = _history.Pending;
            for (int i = 0; i < pending.Count && Plane.IsAlive; i++)
            {
                Plane.Replay(pending[i].Input.Unpack(), dt);
                _history.SetPredicted(pending[i].Seq, Plane.CaptureState(), pending[i].PredictedOrdnance);
            }
            Plane.SetInput(live);
            _smoother.Correct(before, beforeRotation, Plane.Position, Plane.Rotation);
            Plane.SetRenderOffset(_smoother.Position, _smoother.Rotation);

            float error = Vector3.Distance(before, Plane.Position);
            Corrections++;
            LastCorrection = error;
            MaxCorrection = Mathf.Max(MaxCorrection, error);
            TotalCorrection += error;
        }

        void FadeCorrection(float dt)
        {
            _smoother.Decay(dt);
            Plane.SetRenderOffset(_smoother.Position, _smoother.Rotation);
        }

        void MeasurePops(float dt)
        {
            Vector3 position = Plane.transform.position, render = Plane.RenderPosition;
            if (_hasLastPose && Plane.IsAlive)
            {
                Vector3 expected = Plane.Velocity * dt;
                _rawPop = Mathf.Max(_rawPop, (position - _lastTransform - expected).magnitude);
                _drawnPop = Mathf.Max(_drawnPop, (render - _lastRender - expected).magnitude);
            }
            _lastTransform = position;
            _lastRender = render;
            _hasLastPose = Plane.IsAlive;
        }

        // ---- Other clients ----

        void ShowRemote(float dt)
        {
            if (_newestSnapshot <= 0)
                return;
            // It runs on while the plane is down, for the launches and blasts still to show.
            double t = _clock.Advance(dt, _newestSnapshot);
            s_viewTime = t; // every remote plane's clock runs the same delay behind the same snapshots
            while (_events.TryTake(t, out var message, out double at))
                ShowOrdnance(message, (float)(t - at));
            if (_buffer.Count == 0 || !Plane.IsAlive)
                return;
            if (_buffer.Sample(t, out var position, out var rotation, out var newer))
                Plane.ShowInterpolated(newer, position, rotation);
        }

        // ---- Both ----

        void ApplyCombat(in PlaneSnapshot s)
        {
            if (!s.Alive || !Plane.IsAlive)
                return;
            if (_health != null)
            {
                s.Health.Unpack(_fractions);
                _health.ApplyServerHealth(_fractions);
            }
            s.Guns.ApplyTo(_guns);
            ApplyOrdnance(s);
            if (s.CarryingBanner != Plane.CarryingBanner)
            {
                // The carrier's drag, so the owner's replay flies with it from the step the server took the banner.
                Plane.CarryingBanner = s.CarryingBanner;
                if (s.CarryingBanner)
                    s_bannerDrag.Apply(Plane.Modifiers);
                else
                    BannerDrag.Remove(Plane.Modifiers);
            }
        }

        static readonly BannerDrag s_bannerDrag = new();

        /// <summary>
        /// The ammo and the missile lock from a snapshot. Our own rockets and bombs are fired here, so their ammo only
        /// moves by however far the server's differs from what our prediction had after the same input.
        /// </summary>
        void ApplyOrdnance(in PlaneSnapshot s)
        {
            InputHistory.Entry entry = default;
            bool predicted = IsOwner && _history.TryGet(s.AckSeq, out entry) && entry.HasPredicted;
            foreach (var weapon in _ordnance)
            {
                if (weapon == null)
                    continue;
                int server = s.Ordnance.Ammo(weapon.Kind);
                if (!IsOwner || !weapon.PredictsLaunches)
                {
                    weapon.SetServerAmmo(server);
                    continue;
                }
                int drift = predicted ? server - entry.PredictedOrdnance.Ammo(weapon.Kind) : 0;
                if (drift == 0)
                    continue;
                weapon.SetServerAmmo(weapon.Ammo + drift);
                _history.CorrectAmmo(weapon.Kind, drift);
            }
            if (_missiles == null)
                return;
            PlaneController target = null;
            if (s.Ordnance.HasLock && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(s.Ordnance.LockTarget, out var obj)
                && obj.TryGetComponent(out NetworkPlane locked))
                target = locked.Plane;
            _missiles.SetServerLock(target, s.Ordnance.LockProgress);
        }

        /// <summary>
        /// Follows the server's deaths and respawns: a new life puts the plane back where the snapshot says (true is
        /// returned), a death destroys it here.
        /// </summary>
        bool FollowLife(in PlaneSnapshot s)
        {
            bool respawned = false;
            if (s.Life != _knownLife)
            {
                _knownLife = s.Life;
                if (s.Alive)
                {
                    if (s.State.IsGrounded) // the opening takeoff: parked, so the gear starts down
                        Plane.SpawnOnGround(s.State.Position, s.State.Rotation);
                    else
                        Plane.Respawn(s.State.Position, s.State.Rotation);
                    Plane.RestoreState(s.State, teleport: true);
                    NetSession.Instance.OnSpawned(Plane);
                    respawned = true;
                }
            }
            if (!s.Alive && Plane.IsAlive)
                Plane.CrashFromNetwork(s.State.Position, s.DeathCause);
            return respawned;
        }
    }
}
