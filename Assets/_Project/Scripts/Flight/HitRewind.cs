using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.Flight
{
    /// <summary>
    /// A plane whose hitboxes a bullet is tested against where the shooter saw it (<see cref="Then"/>) instead of where
    /// they are now (<see cref="Now"/>).
    /// </summary>
    public struct RewoundPlane
    {
        public PlaneController Plane;
        public Pose Then;
        public Pose Now;
    }

    /// <summary>
    /// Lag compensation for one shooter's bullets on a network server (<see cref="PlaneGuns.Rewind"/>). A client draws
    /// other planes a little in the past and its inputs reach the server later still, so a bullet aimed dead on at what
    /// the pilot saw would miss on the server. Instead the server tests it against each target as that pilot saw it.
    /// </summary>
    public interface IHitRewind
    {
        /// <summary>True if <paramref name="plane"/>'s hitboxes are only tested rewound, so the plain casts skip it.</summary>
        bool Rewinds(PlaneController plane);

        /// <summary>
        /// Adds every rewound plane that was within <paramref name="reach"/> of the segment from
        /// <paramref name="from"/> to <paramref name="to"/> to <paramref name="into"/>.
        /// </summary>
        void Gather(Vector3 from, Vector3 to, float reach, List<RewoundPlane> into);
    }

    /// <summary>
    /// A projectile's cast along a path. With <paramref name="only"/> it counts nothing but that plane's hitboxes; without,
    /// whatever the weapon counts.
    /// </summary>
    public delegate bool PlaneCast(Vector3 origin, Vector3 direction, float distance, PlaneController only, out RaycastHit hit);

    /// <summary>
    /// The geometry of a rewound test: a bullet's (or rocket's) path in the past, moved onto the hitboxes as they are now.
    /// </summary>
    public static class HitRewind
    {
        /// <summary>How far a hitbox can stick out from the plane's origin (m): the biggest wingspan's half, and some.</summary>
        public const float PlaneReach = 12f;

        /// <summary>
        /// Whether a projectile's ordinary cast counts <paramref name="collider"/>: with <paramref name="only"/>, just
        /// that plane's; without, everything but the planes <paramref name="rewind"/> tests rewound.
        /// </summary>
        public static bool Counts(IHitRewind rewind, Collider collider, PlaneController only)
        {
            if (only == null && rewind == null)
                return true;
            var plane = collider.attachedRigidbody != null ? collider.attachedRigidbody.GetComponent<PlaneController>() : null;
            return only != null ? plane == only : plane == null || !rewind.Rewinds(plane);
        }

        /// <summary>
        /// The path from <paramref name="origin"/> tested against each plane <paramref name="rewind"/> gathers as the
        /// shooter saw it: the path moves with the plane from there to where its hitboxes are now, so the hit comes back
        /// on them as they are. The nearest such hit, by <paramref name="cast"/>.
        /// </summary>
        public static bool CastRewound(IHitRewind rewind, Vector3 origin, Vector3 direction, float distance, float reach,
            List<RewoundPlane> buffer, PlaneCast cast, out RaycastHit best)
        {
            best = default;
            buffer.Clear();
            rewind.Gather(origin, origin + direction * distance, reach, buffer);
            bool found = false;
            foreach (var target in buffer)
            {
                Vector3 o = origin, d = direction;
                Map(target.Then, target.Now, ref o, ref d);
                if (cast(o, d, found ? best.distance : distance, target.Plane, out var hit))
                {
                    best = hit;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>
        /// <paramref name="point"/> and <paramref name="direction"/> in the world as the target was at
        /// <paramref name="then"/>, moved with it to where it is <paramref name="now"/>.
        /// </summary>
        public static void Map(in Pose then, in Pose now, ref Vector3 point, ref Vector3 direction)
        {
            Quaternion turn = now.rotation * Quaternion.Inverse(then.rotation);
            point = now.position + turn * (point - then.position);
            direction = turn * direction;
        }

        /// <summary>How far <paramref name="point"/> is from the segment <paramref name="from"/>–<paramref name="to"/>.</summary>
        public static float DistanceToSegment(Vector3 point, Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float lengthSq = d.sqrMagnitude;
            float t = lengthSq > 1e-8f ? Mathf.Clamp01(Vector3.Dot(point - from, d) / lengthSq) : 0f;
            return Vector3.Distance(point, from + d * t);
        }
    }
}
