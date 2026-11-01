using UnityEngine;
using WingingIt.Effects;

namespace WingingIt.World
{
    /// <summary>
    /// Sails a boat round a closed route on the sea at a steady speed, bobbing and rocking like a <see cref="Bobber"/>,
    /// leaning into its turns and leaving a foam wake (living-world.md, section 4). Where it is depends only on the
    /// shared clock (<see cref="WorldClock"/>), so every player sees it in the same place with nothing to sync. The
    /// builder lays the route in water deep enough for the hull, clear of the pads and what stands in the sea.
    /// </summary>
    public class BoatRoute : MonoBehaviour
    {
        /// <summary>The wake only runs while the camera is within this far (m).</summary>
        public const float WakeRange = 900f;
        /// <summary>How far (m) ahead and behind the heading is taken over, so it turns smoothly round the route's corners.</summary>
        const float Look = 6f;
        /// <summary>Lean (degrees) per degree the route turns over <see cref="Look"/> either side, and the most.</summary>
        const float LeanPerTurn = 0.3f, MaxLean = 6f;

        [Tooltip("The closed route in world space, at sea level.")]
        [SerializeField] Vector3[] route = new Vector3[0];
        [Tooltip("Metres per second along the route.")]
        [SerializeField] float speed = 4f;
        [Tooltip("Where it is at time 0, as a share of the way round.")]
        [SerializeField, Range(0f, 1f)] float start;
        [Tooltip("Metres up and down.")]
        [SerializeField] float heave = 0.4f;
        [Tooltip("Degrees of roll and pitch.")]
        [SerializeField] float rock = 3f;
        [Tooltip("Seconds per bob.")]
        [SerializeField] float period = 5f;
        [Tooltip("Where the wake trails from, in the boat's own space (the stern at the waterline).")]
        [SerializeField] Vector3 wakeAt;
        [SerializeField] float wakeScale = 1f;

        float[] _cumulative;
        float _phase;
        VfxEffect _wake;
        float _nextWakeCheck;

        public void Configure(Vector3[] route, float speed, float start, float heave, float rock, float period, Vector3 wakeAt,
            float wakeScale)
        {
            this.route = route;
            this.speed = speed;
            this.start = start;
            this.heave = heave;
            this.rock = rock;
            this.period = period;
            this.wakeAt = wakeAt;
            this.wakeScale = wakeScale;
            _cumulative = null;
            var (p, r) = PoseAt(0d);
            transform.SetPositionAndRotation(p, r);
        }

        public Vector3[] Route => route;
        public float Speed => speed;

        public float Length
        {
            get
            {
                Measure();
                return _cumulative[route.Length];
            }
        }

        void Measure()
        {
            if (_cumulative != null)
                return;
            _cumulative = LoopPath.Measure(route);
            // From the route, so it is the same every run (and differs from the next boat along).
            Vector3 first = route.Length > 0 ? route[0] : Vector3.zero;
            _phase = Mathf.Repeat(first.x * 0.137f + first.z * 0.071f, 1f) * Mathf.PI * 2f;
        }

        /// <summary>How far round the route it is at <paramref name="time"/> on the shared clock.</summary>
        public float DistanceAt(double time)
        {
            double length = Length;
            if (length <= 0d)
                return 0f;
            double d = (start * length + speed * time) % length;
            return (float)(d < 0d ? d + length : d);
        }

        /// <summary>Where the boat is, and how it sits, at <paramref name="time"/> on the shared clock.</summary>
        public (Vector3 position, Quaternion rotation) PoseAt(double time)
        {
            Measure();
            if (route.Length < 2 || _cumulative[route.Length] <= 0f)
                return (transform.position, transform.rotation);
            float d = DistanceAt(time);
            Vector3 here = LoopPath.At(route, _cumulative, d).point;
            Vector3 behind = LoopPath.At(route, _cumulative, d - Look).point;
            Vector3 ahead = LoopPath.At(route, _cumulative, d + Look).point;
            Vector3 heading = Flat(ahead - behind);
            // Lean into the turn: a left turn (a negative angle about up) rolls the left side down (+z).
            float turn = Vector3.SignedAngle(Flat(here - behind), Flat(ahead - here), Vector3.up);
            float lean = Mathf.Clamp(-turn * LeanPerTurn, -MaxLean, MaxLean);

            float t = (float)(time % period) * Mathf.PI * 2f / Mathf.Max(0.1f, period) + _phase;
            var position = here + Vector3.up * (Mathf.Sin(t) * heave);
            var tilt = Quaternion.Euler(Mathf.Sin(t * 0.8f + 1.3f) * rock, 0f, Mathf.Sin(t) * rock + lean);
            var facing = heading.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(heading) : transform.rotation;
            return (position, facing * tilt);
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        void OnDisable()
        {
            if (_wake != null)
                _wake.Stop();
            _wake = null;
        }

        void Update()
        {
            var (p, r) = PoseAt(WorldClock.Now);
            transform.SetPositionAndRotation(p, r);
            if (Time.unscaledTime >= _nextWakeCheck)
            {
                _nextWakeCheck = Time.unscaledTime + 0.5f;
                UpdateWake();
            }
        }

        /// <summary>Starts the wake when the camera comes within <see cref="WakeRange"/>, and stops it beyond.</summary>
        void UpdateWake()
        {
            var cam = Camera.main;
            bool near = cam != null && (cam.transform.position - transform.position).sqrMagnitude < WakeRange * WakeRange;
            if (_wake != null && (!_wake.IsEmitting || _wake.transform.parent != transform))
                _wake = null; // stopped or taken back by the pool
            if (near && _wake == null)
                _wake = Vfx.Attach(VfxKind.BoatWake, transform, wakeAt, wakeScale);
            else if (!near && _wake != null)
            {
                _wake.Stop();
                _wake = null;
            }
        }
    }
}
