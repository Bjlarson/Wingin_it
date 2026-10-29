using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Flight;

namespace WingingIt.Net
{
    /// <summary>
    /// One player's plane in a network match. The network object itself is tiny; on spawn it makes the real plane
    /// (<see cref="NetSession.CreatePlane"/>) and drives it by its <see cref="SimRole"/>:
    /// <list type="bullet">
    /// <item>On the server the plane is the real one (<see cref="SimRole.Authority"/>): each step flies the owner's next
    /// queued input (<see cref="ServerInputQueue"/>), and every <see cref="SendInterval"/> steps a
    /// <see cref="PlaneSnapshot"/> goes to every client. Deaths and respawns happen here only.</item>
    /// <item>On the owning client it's <see cref="SimRole.Predicted"/>: each step numbers the input, sends it, and flies
    /// on it at once. A snapshot that disagrees with what the prediction reached for the input it acknowledges puts the
    /// server's state back and replays the inputs after it (<see cref="InputHistory"/>).</item>
    /// <item>On every other client it's <see cref="SimRole.Interpolated"/>: drawn a little in the past between two
    /// snapshots (<see cref="SnapshotBuffer"/>, <see cref="RenderClock"/>).</item>
    /// </list>
    /// A host's own plane is the server's, so it flies straight from the player's input with nothing to predict.
    /// </summary>
    [DefaultExecutionOrder(-30)] // before the plane steps (0), so it flies this step on the input set here
    public class NetworkPlane : NetworkBehaviour
    {
        /// <summary>Physics steps between snapshots: 2 at 50 Hz is 25 a second.</summary>
        public const int SendInterval = 2;
        /// <summary>A prediction this close to the server's state (m, deg, m/s) is left alone.</summary>
        const float PositionTolerance = 0.05f, AngleTolerance = 0.5f, SpeedTolerance = 0.1f;

        readonly NetworkVariable<byte> _classIndex = new();
        readonly NetworkVariable<byte> _team = new();

        // Server
        readonly ServerInputQueue _queue = new();
        ushort _life;
        int _step;

        // Owning client
        readonly InputHistory _history = new();
        uint _seq;
        PlaneSnapshot _latest;
        bool _hasLatest;

        // Other clients
        readonly SnapshotBuffer _buffer = new();
        readonly RenderClock _clock = new();
        ushort _knownLife;

        /// <summary>Raised on the client (or host) that owns the plane, once it exists.</summary>
        public static event Action<NetworkPlane> LocalPlaneSpawned;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => LocalPlaneSpawned = null;

        public PlaneController Plane { get; private set; }
        public int ClassIndex => _classIndex.Value;
        public int Team => _team.Value;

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

        /// <summary>Server only, before spawning: which class and team the plane flies as.</summary>
        public void Configure(int classIndex, int team)
        {
            _classIndex.Value = (byte)classIndex;
            _team.Value = (byte)team;
        }

        public override void OnNetworkSpawn()
        {
            var session = NetSession.Instance;
            Plane = session.CreatePlane(ClassIndex, Team, new Pose(transform.position, transform.rotation), IsOwner);
            Plane.name = $"Plane {OwnerClientId}{(IsOwner ? " (you)" : "")}";
            Plane.Role = IsServer ? SimRole.Authority : IsOwner ? SimRole.Predicted : SimRole.Interpolated;
            if (IsServer)
            {
                Plane.Crashed += OnServerCrashed;
                _life = 1;
                Plane.Respawn(transform.position, transform.rotation);
            }
            if (IsOwner)
                LocalPlaneSpawned?.Invoke(this);
        }

        public override void OnNetworkDespawn()
        {
            if (Plane != null)
                Destroy(Plane.gameObject);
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
            if (Plane != null && IsSpawned && !IsServer && !IsOwner)
                ShowRemote(Time.unscaledDeltaTime);
        }

        // ---- Server ----

        void ServerStep()
        {
            // The plane's state right now is the result of the last step, which flew input LastUsedSeq.
            if (++_step % SendInterval == 0)
                SnapshotRpc(new PlaneSnapshot
                {
                    ServerTime = Time.fixedTimeAsDouble,
                    AckSeq = _queue.LastUsedSeq,
                    Life = _life,
                    Alive = Plane.IsAlive,
                    DeathCause = Plane.LastDeathCause,
                    State = Plane.CaptureState(),
                });
            if (!IsOwnedByServer) // a host's own plane takes the player's input directly
                Plane.SetInput(_queue.Next().Unpack());
        }

        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable, InvokePermission = RpcInvokePermission.Owner)]
        void InputRpc(InputPacket packet) => _queue.Add(packet.LastSeq, packet.Inputs);

        void OnServerCrashed(PlaneController plane, Vector3 point) => StartCoroutine(RespawnLater());

        IEnumerator RespawnLater()
        {
            yield return new WaitForSeconds(NetSession.Instance.RespawnDelay);
            if (Plane == null)
                yield break;
            Pose pose = NetSession.Instance.SpawnPose(Team, (int)OwnerClientId);
            Plane.Respawn(pose.position, pose.rotation);
            _life++;
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        void SnapshotRpc(PlaneSnapshot snapshot)
        {
            if (Plane == null)
                return;
            Snapshots++;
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
        }

        // ---- Owning client ----

        void OwnerStep(float dt)
        {
            FlightInput live = Plane.CurrentInput;
            if (_seq > 0 && Plane.IsAlive)
                _history.SetPredicted(_seq, Plane.CaptureState()); // where the last step's input took us

            if (_hasLatest)
            {
                _hasLatest = false;
                Reconcile(_latest, dt);
            }

            if (!Plane.IsAlive)
            {
                _history.Clear();
                return;
            }

            // Fly on exactly what the server will get.
            var packed = PackedInput.Pack(live);
            Plane.SetInput(packed.Unpack());
            _history.Add(++_seq, packed, Time.realtimeSinceStartupAsDouble);
            InputRpc(new InputPacket { LastSeq = _seq, Inputs = _history.Newest(InputPacket.Redundancy) });
        }

        void Reconcile(in PlaneSnapshot s, float dt)
        {
            if (FollowLife(s))
            {
                _history.Clear(); // a new life: nothing flown before it counts
                return;
            }
            if (!s.Alive || !Plane.IsAlive)
                return;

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
            FlightInput live = Plane.CurrentInput;
            Plane.RestoreState(s.State);
            var pending = _history.Pending;
            for (int i = 0; i < pending.Count && Plane.IsAlive; i++)
            {
                Plane.Replay(pending[i].Input.Unpack(), dt);
                _history.SetPredicted(pending[i].Seq, Plane.CaptureState());
            }
            Plane.SetInput(live);

            float error = Vector3.Distance(before, Plane.Position);
            Corrections++;
            LastCorrection = error;
            MaxCorrection = Mathf.Max(MaxCorrection, error);
            TotalCorrection += error;
        }

        // ---- Other clients ----

        void ShowRemote(float dt)
        {
            if (_buffer.Count == 0 || !Plane.IsAlive)
                return;
            double t = _clock.Advance(dt, _buffer.NewestTime);
            if (_buffer.Sample(t, out var position, out var rotation, out var newer))
                Plane.ShowInterpolated(newer, position, rotation);
        }

        // ---- Both ----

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
                    Plane.Respawn(s.State.Position, s.State.Rotation);
                    Plane.RestoreState(s.State, teleport: true);
                    respawned = true;
                }
            }
            if (!s.Alive && Plane.IsAlive)
                Plane.CrashFromNetwork(s.State.Position, s.DeathCause);
            return respawned;
        }
    }
}
