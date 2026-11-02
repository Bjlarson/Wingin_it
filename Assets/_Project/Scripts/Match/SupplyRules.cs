using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.Match
{
    /// <summary>
    /// Supply drops (Design/02-Mechanics/objectives.md#supply-drops-built-2026-11-01): every <see cref="Interval"/> of play
    /// (the first after <see cref="FirstDrop"/>) a crate appears <see cref="DropHeight"/> over a spot on the map, away
    /// from both home fields (<see cref="PickPoint"/>), and comes down under a parachute at <see cref="FallSpeed"/>. The
    /// first plane to fly within <see cref="GrabRadius"/> of it takes it: every part, all HP and all ammo back, as a full
    /// repair, and <see cref="GrabPoints"/> to the pilot and its team. A crate nobody takes is gone
    /// <see cref="GroundTime"/> after it lands. Pure, so the rules are EditMode-testable.
    /// </summary>
    public sealed class SupplyRules
    {
        /// <summary>Seconds of play before the first drop.</summary>
        public float FirstDrop = 45f;
        /// <summary>Seconds between drops.</summary>
        public float Interval = 75f;
        /// <summary>Drops out at once; a drop due while this many are out waits for one to go.</summary>
        public int MaxOut = 2;
        /// <summary>The crate appears this high over the ground (m).</summary>
        public float DropHeight = 300f;
        /// <summary>...and comes down at this speed (m/s): 50 s from the top.</summary>
        public float FallSpeed = 6f;
        /// <summary>Seconds a crate sits on the ground before it's gone.</summary>
        public float GroundTime = 30f;
        /// <summary>A plane this close to the crate (m) takes it.</summary>
        public float GrabRadius = 30f;
        public int GrabPoints = 50;
        /// <summary>Drops land within this share of the flight boundary's radius from its centre.</summary>
        public float AreaShare = 0.75f;
        /// <summary>...at least this far from every home field (m, flat)...</summary>
        public float HomeClearance = 1200f;
        /// <summary>...and this far from the last drop (m, flat), when the map has room.</summary>
        public float Spread = 900f;
        /// <summary>Seed for the drop spots; 0 picks one per match.</summary>
        public int Seed;
        /// <summary>A bot goes for a crate within this distance (m) while it's still this high over the ground (m).</summary>
        public float BotReach = 3000f;
        public float BotMinHeight = 40f;
        /// <summary>Bots at these roster slots and up can go (Teams keeps 0 to 2 on Central and 3 on the radar).</summary>
        public int BotFirstSlot = 4;

        /// <summary>Seconds of the descent from <see cref="DropHeight"/>.</summary>
        public float FallTime => FallSpeed > 0f ? DropHeight / FallSpeed : 0f;
        /// <summary>Seconds a crate is out, falling and on the ground.</summary>
        public float Lifetime => FallTime + GroundTime;

        /// <summary>Height over the ground of a crate <paramref name="age"/> seconds after it appeared.</summary>
        public float HeightAt(float age) => Mathf.Max(0f, DropHeight - FallSpeed * Mathf.Max(0f, age));

        /// <summary>
        /// Whether a drop is due <paramref name="playTime"/> seconds into play, the last one at <paramref name="lastDrop"/>
        /// (negative: none yet), with <paramref name="outNow"/> crates out.
        /// </summary>
        public bool Due(float playTime, float lastDrop, int outNow) =>
            outNow < MaxOut && playTime >= (lastDrop < 0f ? FirstDrop : lastDrop + Interval);

        /// <summary>True if a plane at <paramref name="plane"/> is close enough to take a crate at <paramref name="crate"/>.</summary>
        public bool InReach(Vector3 plane, Vector3 crate) => (plane - crate).sqrMagnitude <= GrabRadius * GrabRadius;

        /// <summary>
        /// A spot for the next drop (flat x, z): random in the circle <see cref="AreaShare"/> of
        /// <paramref name="radius"/> round <paramref name="center"/>, at least <see cref="HomeClearance"/> from every one
        /// of <paramref name="homes"/> and, if the map has room, <see cref="Spread"/> from <paramref name="last"/>. Tries
        /// the rule a few dozen times, then takes the try furthest from the homes.
        /// </summary>
        public Vector2 PickPoint(System.Random rng, Vector2 center, float radius, IReadOnlyList<Vector2> homes, Vector2? last)
        {
            Vector2 best = center;
            float bestClear = float.MinValue;
            float area = radius * AreaShare;
            for (int i = 0; i < 48; i++)
            {
                double angle = rng.NextDouble() * System.Math.PI * 2.0;
                float r = area * Mathf.Sqrt((float)rng.NextDouble()); // even over the disc
                var p = center + new Vector2(Mathf.Cos((float)angle), Mathf.Sin((float)angle)) * r;
                float clear = float.MaxValue;
                if (homes != null)
                    foreach (var h in homes)
                        clear = Mathf.Min(clear, Vector2.Distance(p, h));
                bool spread = last == null || Vector2.Distance(p, last.Value) >= Spread;
                if (clear >= HomeClearance && spread)
                    return p;
                if (spread && clear > bestClear) // never the last spot again if it can be helped
                    (best, bestClear) = (p, clear);
            }
            return best;
        }

        /// <summary>The plane that takes a crate: the nearest of <paramref name="planes"/> in reach, or -1.</summary>
        public int Taker(Vector3 crate, IReadOnlyList<Vector3> planes)
        {
            int taker = -1;
            float best = float.MaxValue;
            for (int i = 0; i < planes.Count; i++)
            {
                float d = (planes[i] - crate).sqrMagnitude;
                if (d <= GrabRadius * GrabRadius && d < best)
                    (taker, best) = (i, d);
            }
            return taker;
        }

        /// <summary>Scores a crate taken: <see cref="GrabPoints"/> to the pilot and its team.</summary>
        public void Apply(MatchScore score, object pilot, int team)
        {
            var known = score.Get(pilot);
            score.AwardPoints(team, pilot, known?.Name, GrabPoints, "Supplies");
        }
    }
}
