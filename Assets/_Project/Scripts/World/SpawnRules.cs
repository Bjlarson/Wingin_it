using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.World
{
    /// <summary>
    /// The pure rules behind where planes appear (Design/02-Mechanics/flight-model.md#spawning): an air respawn over its
    /// field, facing the map's middle, clear of the ground; and the order a team files up beside the runway for the
    /// opening takeoff. Also the ground probe the placement (and the map's pieces) measure clearance with.
    /// </summary>
    public static class SpawnRules
    {
        /// <summary>An air spawn sits this far (m, flat) from the field's middle, toward the way it faces.</summary>
        public const float AirSpawnLead = 150f;
        /// <summary>At least this far (m) above the runway...</summary>
        public const float AirSpawnHeight = 250f;
        /// <summary>...and this far above the highest thing round it and on the way out (see <see cref="AirSpawnAltitude"/>).</summary>
        public const float AirSpawnClearance = 150f;
        /// <summary>How far round the spawn (and ahead of it) the ground is checked for the clearance (m).</summary>
        public const float ClearanceRadius = 300f;
        /// <summary>How far ahead of the spawn the second clearance check is (m): the first few seconds of flight.</summary>
        public const float ClearanceAhead = 500f;
        /// <summary>Kept this far (m) under the play area's ceiling, out of its warning band.</summary>
        public const float CeilingMargin = 200f;
        /// <summary>A field closer than this (m, flat) to the map's middle is the middle: its spawns face the enemy home.</summary>
        public const float MiddleRadius = 400f;

        /// <summary>
        /// The level heading an air spawn over a field at <paramref name="field"/> faces: toward <paramref name="middle"/>
        /// (halfway between the two homes), or, for a field that is itself the middle, toward
        /// <paramref name="enemyHome"/> (if known). <paramref name="fallback"/> (flattened) when neither gives a heading.
        /// </summary>
        public static Vector3 AirSpawnHeading(Vector3 field, Vector3 middle, Vector3? enemyHome, Vector3 fallback)
        {
            Vector3 toMiddle = Flat(middle - field);
            if (toMiddle.magnitude >= MiddleRadius)
                return toMiddle.normalized;
            if (enemyHome is { } enemy && Flat(enemy - field).sqrMagnitude > 1f)
                return Flat(enemy - field).normalized;
            Vector3 flat = Flat(fallback);
            return flat.sqrMagnitude > 1e-6f ? flat.normalized : Vector3.forward;
        }

        /// <summary>
        /// The world height of an air spawn over a runway at <paramref name="fieldHeight"/>: <see cref="AirSpawnHeight"/>
        /// above it, or <see cref="AirSpawnClearance"/> above <paramref name="groundTop"/> (the highest thing near the
        /// spawn) where that's higher; never into the top <see cref="CeilingMargin"/> under <paramref name="ceiling"/>.
        /// </summary>
        public static float AirSpawnAltitude(float fieldHeight, float groundTop, float ceiling)
        {
            float height = Mathf.Max(fieldHeight + AirSpawnHeight, groundTop + AirSpawnClearance);
            return Mathf.Min(height, ceiling - CeilingMargin);
        }

        /// <summary>Seconds a class takes from a standstill to flying speed at full throttle.</summary>
        public static float SecondsToFlyingSpeed(float stallSpeed, float acceleration) => stallSpeed / Mathf.Max(0.1f, acceleration);

        /// <summary>
        /// The order a team takes the takeoff file in (indices into <paramref name="secondsToFly"/>): the slowest to
        /// flying speed first, so it gets slot 0 at the back of the file with the most room, and the quickest at the
        /// front, where it pulls away from the plane behind instead of running into it. Ties keep their order.
        /// </summary>
        public static List<int> TakeoffOrder(IReadOnlyList<float> secondsToFly)
        {
            var order = new List<int>();
            for (int i = 0; i < secondsToFly.Count; i++)
                order.Add(i);
            order.Sort((a, b) =>
            {
                int bySpeed = secondsToFly[b].CompareTo(secondsToFly[a]);
                return bySpeed != 0 ? bySpeed : a.CompareTo(b);
            });
            return order;
        }

        static readonly RaycastHit[] s_hits = new RaycastHit[16];

        /// <summary>
        /// The highest solid surface (ground, sea, building) at <paramref name="xz"/> or within <paramref name="radius"/> of
        /// it. Planes don't count: they may be flying through.
        /// </summary>
        public static float HighestPointNear(Vector2 xz, float radius)
        {
            float best = 0f;
            for (int ring = 0; ring <= 2; ring++)
            {
                float r = radius * ring / 2f;
                int samples = ring == 0 ? 1 : 12;
                for (int k = 0; k < samples; k++)
                {
                    float a = k * Mathf.PI * 2f / samples;
                    var from = new Vector3(xz.x + Mathf.Cos(a) * r, 2000f, xz.y + Mathf.Sin(a) * r);
                    int n = Physics.RaycastNonAlloc(from, Vector3.down, s_hits, 3000f, ~0, QueryTriggerInteraction.Ignore);
                    for (int h = 0; h < n; h++)
                        if (s_hits[h].rigidbody == null)
                            best = Mathf.Max(best, s_hits[h].point.y);
                }
            }
            return best;
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}
