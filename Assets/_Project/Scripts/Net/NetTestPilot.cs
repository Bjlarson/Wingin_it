using UnityEngine;
using WingingIt.Flight;
using WingingIt.World;

namespace WingingIt.Net
{
    /// <summary>
    /// Flies an unattended test client's plane (<c>-autopilot</c>): a wide, weaving circuit round the middle of the map
    /// that climbs and dives, with a boost now and then, so its prediction gets turns, speed changes and the odd stall
    /// to keep up with. Each client flies a little behind the one before it, so test screenshots catch the others.
    /// With <c>-hunt</c> it goes after the nearest enemy plane instead, aiming at the guns' lead point as it's drawn here
    /// and firing when it's lined up, so the guns and damage get tested too. With <c>-steady</c> the circuit is one
    /// level, even turn at a steady speed, so a hunter can stay on it and fire long bursts. With <c>-ordnance</c> a hunter
    /// also fires rockets when their lead point is lined up and a missile at each lock, and any plane with bombs drops
    /// one every <see cref="bombEvery"/> seconds. With <c>-ability</c> it presses the class's ability every
    /// <see cref="abilityEvery"/> seconds, ready or not. With <c>-raid</c> the circuit goes round the enemy's home field
    /// instead, inside its AA's reach. With <c>-run</c> (Capture the Banner) it flies banner runs: in from the side to
    /// a lead-in point, then low and straight through the enemy's stand, and once it's towing the banner the same into
    /// its own stand; round again from the lead-in after a miss.
    /// </summary>
    [RequireComponent(typeof(PlaneController))]
    public class NetTestPilot : MonoBehaviour
    {
        [SerializeField] float radius = 700f;
        [SerializeField] float height = 280f;
        [SerializeField] float lapSeconds = 70f;
        [Tooltip("With -raid: the circuit's radius round the enemy home field (m).")]
        [SerializeField] float raidRadius = 350f;
        [Tooltip("Hunting: how far off an enemy is still chased (m).")]
        [SerializeField] float huntRange = 1500f;
        [Tooltip("Hunting: fire when the lead point is this close to the nose (deg) and nearer than fireRange.")]
        [SerializeField] float fireAngle = 5f;
        [SerializeField] float fireRange = 650f;
        [Tooltip("Hunting: never chase lower than this over the ground (m).")]
        [SerializeField] float floor = 120f;
        [Tooltip("With -ordnance: seconds between bombs.")]
        [SerializeField] float bombEvery = 9f;
        [Tooltip("With -ability: seconds between presses of the ability button.")]
        [SerializeField] float abilityEvery = 7f;
        [Tooltip("With -run: how far out to the side of a stand the run lines up (m), and how high over the ground it passes through.")]
        [SerializeField] float runLeadIn = 1400f;
        [SerializeField] float runHeight = 15f;

        PlaneController _plane;
        PlaneGuns _guns;
        PlaneRockets _rockets;
        PlaneMissiles _missiles;
        PlaneBombs _bombs;
        float _phase;
        BannerStand _runStand;
        Vector3 _runSide;
        bool _onFinal;

        void Awake()
        {
            _plane = GetComponent<PlaneController>();
            _guns = GetComponent<PlaneGuns>();
            _rockets = GetComponent<PlaneRockets>();
            _missiles = GetComponent<PlaneMissiles>();
            _bombs = GetComponent<PlaneBombs>();
        }

        void Start()
        {
            var net = NetSession.Instance != null ? NetSession.Instance.Network : null;
            _phase = net != null ? net.LocalClientId * 0.12f : 0f; // ~85 m apart round the circuit
        }

        void Update()
        {
            if (!_plane.IsAlive)
                return;
            if (NetLaunch.Current.Hunt && TryHunt(out var attack))
            {
                _plane.SetInput(WithBombs(attack));
                return;
            }
            if (NetLaunch.Current.Run && TryRun(out var run))
            {
                _plane.SetInput(run);
                return;
            }
            var boundary = FlightBoundary.Active;
            Vector3 center = boundary != null ? boundary.Center : Vector3.zero;
            float circuit = radius;
            var enemyHome = NetLaunch.Current.Raid ? Airfield.HomeOf(1 - _plane.Team) : null;
            if (enemyHome != null)
            {
                center = enemyHome.transform.position; // inside its AA's reach
                circuit = raidRadius;
            }
            // On the server's clock, so every client's circuit lines up.
            var net = NetSession.Instance != null ? NetSession.Instance.Network : null;
            float t = net != null && net.IsListening ? (float)net.ServerTime.Time : Time.time;
            bool steady = NetLaunch.Current.Steady;
            float angle = _phase + t / (steady ? lapSeconds * 2f : lapSeconds) * Mathf.PI * 2f;
            float weave = steady || enemyHome != null ? 0f : Mathf.Sin(t * 0.45f) * 160f;
            var target = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (circuit + weave);
            var terrain = Terrain.activeTerrain;
            float ground = terrain != null ? Mathf.Max(0f, terrain.SampleHeight(target) + terrain.transform.position.y) : 0f;
            target.y = steady ? Mathf.Max(ground, 150f) + height : ground + height + Mathf.Sin(t * 0.3f) * 120f;

            FlightAutopilot.SteerTowards(_plane.Position, _plane.Rotation, target, 3f, 15f,
                out float pitch, out float yaw, out float roll);
            _plane.SetInput(WithBombs(new FlightInput
            {
                Pitch = pitch,
                Yaw = yaw,
                Roll = roll,
                Throttle = steady ? 0f : Mathf.Sin(t * 0.21f),
                Boost = !steady && Mathf.Repeat(t, 17f) < 2.5f,
                Style = ControlStyle.AutoLevel,
            }));
        }

        /// <summary>
        /// With <c>-ordnance</c>, holds the bomb button for a moment every <see cref="bombEvery"/> s (one bomb); with
        /// <c>-ability</c>, the ability button every <see cref="abilityEvery"/> s.
        /// </summary>
        FlightInput WithBombs(FlightInput input)
        {
            if (NetLaunch.Current.Ordnance && _bombs != null && _bombs.IsEquipped)
                input.DropBomb = Mathf.Repeat(Time.time, bombEvery) < 0.3f;
            if (NetLaunch.Current.Ability)
                input.UseAbility = Mathf.Repeat(Time.time + _phase * 10f, abilityEvery) < 0.3f;
            return input;
        }

        static float GroundAt(Vector3 point)
        {
            var terrain = Terrain.activeTerrain;
            return terrain != null ? Mathf.Max(0f, terrain.SampleHeight(point) + terrain.transform.position.y) : 0f;
        }

        /// <summary>
        /// A banner run: to the enemy's stand, or ours while towing. Lines up at a point <see cref="runLeadIn"/> out to the
        /// side of the stand (across its runway's line, so not over its field's AA), then follows a point 400 m ahead on the
        /// line through the stand at <see cref="runHeight"/>, slowly. False with no stands (not a Banner match).
        /// </summary>
        bool TryRun(out FlightInput input)
        {
            input = default;
            int team = _plane.Team;
            var stand = BannerStand.Of(_plane.CarryingBanner ? team : 1 - team);
            if (stand == null)
                return false;
            Vector3 at = stand.Position;
            if (stand != _runStand)
            {
                // A new target: line up from whichever side of it we're on.
                _runStand = stand;
                _onFinal = false;
                var field = Airfield.HomeOf(stand.Team);
                Vector3 away = field != null ? Vector3.ProjectOnPlane(at - field.transform.position, Vector3.up).normalized : Vector3.forward;
                _runSide = new Vector3(away.z, 0f, -away.x);
                if (Vector3.Dot(_plane.Position - at, _runSide) < 0f)
                    _runSide = -_runSide;
            }
            Vector3 leadIn = at + _runSide * runLeadIn;
            Vector3 flat = Vector3.ProjectOnPlane(_plane.Position - leadIn, Vector3.up);
            if (!_onFinal && flat.magnitude < 250f)
                _onFinal = true;
            float past = Vector3.Dot(_plane.Position - at, -_runSide); // along the run, beyond the stand
            if (_onFinal && past > 500f)
                _onFinal = false; // through and missed (or a capture's done): round again

            Vector3 aim;
            if (_onFinal)
            {
                aim = at + _runSide * Mathf.Max(-past - 400f, -900f); // a carrot 400 m ahead on the line
                aim.y = GroundAt(at) + runHeight;
            }
            else
            {
                aim = leadIn;
                aim.y = GroundAt(leadIn) + 220f;
            }
            FlightAutopilot.SteerTowards(_plane.Position, _plane.Rotation, aim, 3f, 15f, out float pitch, out float yaw, out float roll);
            input = new FlightInput
            {
                Pitch = pitch,
                Yaw = yaw,
                Roll = roll,
                Throttle = _onFinal ? 0.2f : 1f,
                Style = ControlStyle.AutoLevel,
            };
            return true;
        }

        bool TryHunt(out FlightInput input)
        {
            input = default;
            PlaneController target = null;
            float best = huntRange;
            foreach (var other in PlaneController.All)
            {
                if (other == _plane || !other.IsAlive || other.Team == _plane.Team)
                    continue;
                float d = Vector3.Distance(other.transform.position, _plane.transform.position);
                if (d < best)
                {
                    best = d;
                    target = other;
                }
            }
            if (target == null)
                return false;

            Vector3 aim = target.transform.position;
            float distance = best;
            if (_guns != null && _guns.TryGetLeadPoint(target, out var lead, out distance))
                aim = lead;
            var terrain = Terrain.activeTerrain;
            float ground = terrain != null ? Mathf.Max(0f, terrain.SampleHeight(aim) + terrain.transform.position.y) : 0f;
            aim.y = Mathf.Max(aim.y, ground + floor);

            FlightAutopilot.SteerTowards(_plane.Position, _plane.Rotation, aim, 3f, 15f,
                out float pitch, out float yaw, out float roll);
            Vector3 nose = _plane.Rotation * Vector3.forward;
            float off = Vector3.Angle(nose, aim - _plane.Position);
            bool ordnance = NetLaunch.Current.Ordnance;
            bool rockets = ordnance && _rockets != null && _rockets.IsEquipped && _rockets.Ammo > 0
                && _rockets.TryGetLeadPoint(target, out var rocketLead, out float rocketDistance)
                && rocketDistance < _rockets.Stats.Range * 0.5f && Vector3.Angle(nose, rocketLead - _plane.Position) < fireAngle;
            // A press per lock: the launcher needs the button let go before the next.
            bool missile = ordnance && _missiles != null && _missiles.IsLocked && Mathf.Repeat(Time.time, 1f) < 0.5f;
            input = new FlightInput
            {
                Pitch = pitch,
                Yaw = yaw,
                Roll = roll,
                Throttle = distance > 300f ? 1f : 0f,
                Boost = distance > 800f,
                FireGuns = off < fireAngle && distance < fireRange,
                FireRockets = rockets,
                FireMissile = missile,
                Style = ControlStyle.AutoLevel,
            };
            return true;
        }
    }
}
