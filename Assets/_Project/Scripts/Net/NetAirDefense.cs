using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.World;

namespace WingingIt.Net
{
    /// <summary>
    /// The AA guns in a network match. Every peer spawns the same mode pieces from the map's layout
    /// (<see cref="NetSession"/>), so the guns are matched by place, not as network objects: each side sorts them the same
    /// way (<see cref="SortKey"/>). The server's guns are the real ones; <see cref="SendInterval"/> steps apart it sends
    /// every gun's aim and whether it's firing (<see cref="AirDefenseState"/>, unreliable), and each shell that hits a
    /// plane (<see cref="AirDefenseHit"/>). On a client every gun is <see cref="AAGun.ServerDriven"/>: it swings to the
    /// server's aim and fires for show, and bursts on a plane where the server's shell did, beside the plane as drawn.
    /// Damage, and so kill credit, is the server's alone.
    /// </summary>
    public class NetAirDefense : MonoBehaviour
    {
        const string StateMessage = "WingingIt.AA";
        const string HitMessage = "WingingIt.AAHit";

        [Tooltip("Physics steps between AA updates: 5 at 50 Hz is 10 a second.")]
        [SerializeField, Min(1)] int sendInterval = 5;

        readonly List<AAGun> _guns = new();
        readonly List<ulong> _clients = new();
        NetworkManager _net;
        bool _serving, _client, _countWarned;
        int _step;

        /// <summary>The guns in the order both sides agree on.</summary>
        public IReadOnlyList<AAGun> Guns => _guns;
        /// <summary>Server: shells that hit a plane. Client: the server's hits shown here.</summary>
        public int Hits { get; private set; }
        /// <summary>Client: AA updates taken (a different gun count than the server's is skipped).</summary>
        public int Updates { get; private set; }

        public int FiringCount
        {
            get
            {
                int n = 0;
                foreach (var gun in _guns)
                    if (gun != null && gun.IsFiring)
                        n++;
                return n;
            }
        }

        void Awake() => _net = GetComponent<NetworkManager>();

        public void BeginServer() => _serving = true;

        public void BeginClient()
        {
            _client = true;
            _net.CustomMessagingManager.RegisterNamedMessageHandler(StateMessage, OnState);
            _net.CustomMessagingManager.RegisterNamedMessageHandler(HitMessage, OnHit);
        }

        void OnDestroy()
        {
            foreach (var gun in _guns)
                if (gun != null)
                    gun.HitPlane -= OnServerHit;
        }

        /// <summary>
        /// The guns' agreed order: by place (x, then z, then y, to the decimetre), which every peer computes alike from
        /// the same layout.
        /// </summary>
        public static int SortKey(Vector3 a, Vector3 b)
        {
            int c = Mathf.RoundToInt(a.x * 10f).CompareTo(Mathf.RoundToInt(b.x * 10f));
            if (c == 0)
                c = Mathf.RoundToInt(a.z * 10f).CompareTo(Mathf.RoundToInt(b.z * 10f));
            if (c == 0)
                c = Mathf.RoundToInt(a.y * 10f).CompareTo(Mathf.RoundToInt(b.y * 10f));
            return c;
        }

        /// <summary>Takes up the guns again whenever the set changes (mode pieces built or cleared).</summary>
        void RefreshGuns()
        {
            bool same = _guns.Count == AAGun.All.Count;
            for (int i = 0; same && i < _guns.Count; i++)
                same = _guns[i] != null;
            if (same)
                return;
            foreach (var gun in _guns)
                if (gun != null)
                    gun.HitPlane -= OnServerHit;
            _guns.Clear();
            _guns.AddRange(AAGun.All);
            _guns.Sort((a, b) => SortKey(a.transform.position, b.transform.position));
            if (_guns.Count > AirDefenseState.MaxGuns)
                _guns.RemoveRange(AirDefenseState.MaxGuns, _guns.Count - AirDefenseState.MaxGuns);
            foreach (var gun in _guns)
            {
                if (_serving)
                    gun.HitPlane += OnServerHit;
                else
                    gun.ServerDriven = true;
            }
        }

        // ---- Server ----

        void FixedUpdate()
        {
            if (!_serving || !_net.IsListening)
                return;
            RefreshGuns();
            if (++_step % sendInterval != 0 || _guns.Count == 0 || !TryGetClients())
                return;
            var state = new AirDefenseState { Aims = new PackedAim[_guns.Count] };
            for (int i = 0; i < _guns.Count; i++)
            {
                state.Aims[i] = PackedAim.Pack(_guns[i].AimDirection);
                if (_guns[i].IsFiring)
                    state.Firing |= 1u << i;
            }
            using var writer = new FastBufferWriter(8 + 4 * _guns.Count, Allocator.Temp);
            writer.WriteNetworkSerializable(state);
            _net.CustomMessagingManager.SendNamedMessage(StateMessage, _clients, writer, NetworkDelivery.UnreliableSequenced);
        }

        void OnServerHit(AAGun gun, PlaneHealth target, PartDamageInfo info)
        {
            Hits++;
            var victim = NetworkPlane.Of(target.Plane);
            int index = _guns.IndexOf(gun);
            if (victim == null || index < 0 || !TryGetClients())
                return;
            var hitboxes = target.Plane.HitboxPose;
            var hit = new AirDefenseHit
            {
                Gun = (byte)index,
                Target = victim.NetworkObjectId,
                LocalPoint = Quaternion.Inverse(hitboxes.rotation) * (info.Point - hitboxes.position),
            };
            using var writer = new FastBufferWriter(32, Allocator.Temp);
            writer.WriteNetworkSerializable(hit);
            _net.CustomMessagingManager.SendNamedMessage(HitMessage, _clients, writer, NetworkDelivery.Unreliable);
        }

        /// <summary>Every connected client but a host's own; false if there are none.</summary>
        bool TryGetClients()
        {
            _clients.Clear();
            foreach (ulong id in _net.ConnectedClientsIds)
                if (id != _net.LocalClientId)
                    _clients.Add(id);
            return _clients.Count > 0;
        }

        // ---- Client ----

        void OnState(ulong sender, FastBufferReader reader)
        {
            reader.ReadNetworkSerializable(out AirDefenseState state);
            RefreshGuns();
            if (_guns.Count == 0)
                return; // the map is still loading
            if (state.Aims == null || state.Aims.Length != _guns.Count)
            {
                if (!_countWarned)
                    Debug.LogWarning($"[Net] The server has {state.Aims?.Length ?? 0} AA guns, this client {_guns.Count}: not shown");
                _countWarned = true;
                return;
            }
            Updates++;
            for (int i = 0; i < _guns.Count; i++)
                _guns[i].ApplyServerState(state.Aims[i].Unpack(), state.IsFiring(i));
        }

        void OnHit(ulong sender, FastBufferReader reader)
        {
            reader.ReadNetworkSerializable(out AirDefenseHit hit);
            if (hit.Gun >= _guns.Count || !_net.SpawnManager.SpawnedObjects.TryGetValue(hit.Target, out var obj)
                || !obj.TryGetComponent(out NetworkPlane victim) || victim.Plane == null || !victim.Plane.IsAlive)
                return;
            Hits++;
            var plane = victim.Plane;
            _guns[hit.Gun].ShowServerHit(plane.RenderPosition + plane.RenderRotation * hit.LocalPoint);
        }

        /// <summary>For the stats: e.g. "aa 6 guns, 1 firing, 4 hits" (a client: "4 hits shown, 512 updates").</summary>
        public string StatsText()
        {
            string text = $"aa {_guns.Count} guns, {FiringCount} firing, {Hits} hits";
            return _client ? text + $" shown, {Updates} updates" : text;
        }
    }
}
