using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.World
{
    /// <summary>
    /// A puffy cloud made of overlapping ellipsoid puffs, used as cover (<see cref="CloudCover"/>). The puffs are the
    /// cover volume and match the rendered puffs, one child each in order. Only the bank's position counts: don't rotate
    /// or scale it. A drifting bank (<see cref="Drift"/>, living-world.md section 3) moves itself: every frame it sets its
    /// position, its live <see cref="Puffs"/> and its children from <see cref="CloudMotion.Pose"/> on the shared clock, so
    /// what you see and what hides you never disagree. Nothing else may move it.
    /// </summary>
    public class CloudBank : MonoBehaviour
    {
        static readonly List<CloudBank> s_all = new();

        /// <summary>Every enabled cloud bank in the loaded scenes.</summary>
        public static IReadOnlyList<CloudBank> All => s_all;

        [Tooltip("The puffs at rest, relative to the bank.")]
        [SerializeField] CloudPuff[] puffs = System.Array.Empty<CloudPuff>();
        [SerializeField] CloudDrift drift;
        [Tooltip("A child's scale per metre of its puff's radii: 1 for the unit-radius puff meshes, 2 for unit spheres.")]
        [SerializeField] float partScale = 1f;

        CloudPuff[] _live;
        Transform[] _parts;
        Vector3 _boundsOffset;
        float _boundsRadius;

        /// <summary>The puffs as they are now (relative to the bank's position): the cover volume.</summary>
        public IReadOnlyList<CloudPuff> Puffs => _live ?? puffs;
        /// <summary>The puffs at rest, before drifting, breathing and keep-outs.</summary>
        public IReadOnlyList<CloudPuff> RestPuffs => puffs;
        public CloudDrift Drift => drift;
        public bool Drifts => drift.enabled;
        /// <summary>A sphere around every puff, for quick rejection.</summary>
        public Vector3 BoundsCenter => transform.position + _boundsOffset;
        public float BoundsRadius => _boundsRadius;

        /// <summary>Seconds it stays full size before shrinking away at the downwind end (infinite if it doesn't drift).</summary>
        public float SecondsLeft => drift.enabled ? CloudMotion.SecondsLeft(drift, WorldClock.Now) : float.PositiveInfinity;

        void OnEnable()
        {
            s_all.Add(this);
            if (drift.enabled)
                Animate();
            else
                RecalculateBounds(puffs);
        }

        void OnDisable() => s_all.Remove(this);

        void Update()
        {
            if (drift.enabled)
                Animate();
        }

        public void Configure(CloudPuff[] cloudPuffs, CloudDrift cloudDrift = default, float childScale = 1f)
        {
            puffs = cloudPuffs ?? System.Array.Empty<CloudPuff>();
            drift = cloudDrift;
            partScale = childScale;
            _live = null;
            _parts = null;
            RecalculateBounds(puffs);
        }

        /// <summary>
        /// Where the bank is at <paramref name="time"/> on the shared clock, with its puffs then written into
        /// <paramref name="into"/> (as long as <see cref="RestPuffs"/>). Doesn't move it: for looking ahead or back.
        /// </summary>
        public Vector3 PoseAt(double time, IReadOnlyList<CloudKeepOut> keepOuts, CloudPuff[] into)
        {
            if (!drift.enabled)
            {
                for (int i = 0; i < puffs.Length; i++)
                    into[i] = puffs[i];
                return transform.position;
            }
            return CloudMotion.Pose(drift, puffs, time, keepOuts, into);
        }

        void Animate()
        {
            if (_live == null || _live.Length != puffs.Length)
                _live = new CloudPuff[puffs.Length];
            if (_parts == null)
            {
                int n = transform.childCount == puffs.Length ? puffs.Length : 0;
                _parts = new Transform[n];
                for (int i = 0; i < n; i++)
                    _parts[i] = transform.GetChild(i);
            }

            transform.position = CloudMotion.Pose(drift, puffs, WorldClock.Now, CloudSky.KeepOuts, _live);
            // A puff shrunk away is scaled to nothing rather than switched off: the minimap photo hides and shows renderers.
            for (int i = 0; i < _parts.Length; i++)
            {
                _parts[i].localPosition = _live[i].center;
                _parts[i].localScale = _live[i].radii * partScale;
            }
            RecalculateBounds(_live);
        }

        void RecalculateBounds(CloudPuff[] from)
        {
            if (from.Length == 0)
            {
                _boundsOffset = Vector3.zero;
                _boundsRadius = 0f;
                return;
            }
            Vector3 min = from[0].center - from[0].radii, max = from[0].center + from[0].radii;
            foreach (var p in from)
            {
                min = Vector3.Min(min, p.center - p.radii);
                max = Vector3.Max(max, p.center + p.radii);
            }
            _boundsOffset = (min + max) * 0.5f;
            _boundsRadius = 0f;
            foreach (var p in from)
                _boundsRadius = Mathf.Max(_boundsRadius, Vector3.Distance(p.center, _boundsOffset) + CloudMotion.MaxRadius(p.radii));
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 1f, 1f, 0.6f);
            foreach (var p in Puffs)
            {
                Gizmos.matrix = Matrix4x4.TRS(transform.position + p.center, Quaternion.identity, p.radii);
                Gizmos.DrawWireSphere(Vector3.zero, 1f);
            }
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
