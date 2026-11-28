using System;
using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.World
{
    /// <summary>
    /// How one <see cref="CloudBank"/> moves (living-world.md, section 3): it drifts down the wind along a line across
    /// the map, swaying from side to side so neighbouring banks bunch up and part, bobs, and breathes. Past the edge of the
    /// map it shrinks away and comes back in at the upwind end, growing. Every bank of a map drifts at the same speed round
    /// a path of the same length, so they keep their spacing and the map never empties. The builder fills it in;
    /// <see cref="CloudMotion"/> turns it into puffs.
    /// </summary>
    [Serializable]
    public struct CloudDrift
    {
        public bool enabled;
        [Tooltip("The middle of the map (x, z) the path is measured from.")]
        public Vector2 middle;
        [Tooltip("The flat unit vector the bank drifts along.")]
        public Vector2 wind;
        [Tooltip("How far from the middle (m) its path reaches, down the wind and up it, before it starts again upwind.")]
        public float reach;
        [Tooltip("It shrinks away (or grows back) over its last this-many metres from the middle before the reach.")]
        public float fade;
        [Tooltip("Metres per second down the wind.")]
        public float speed;
        [Tooltip("Where it is down the wind at time 0 (m from the middle).")]
        public float start;
        [Tooltip("Its line across the wind (m from the middle, to the right of the wind).")]
        public float lane;
        [Tooltip("Metres either side of its lane it sways, seconds per sway, and where in the sway it starts (radians).")]
        public float sway, swayPeriod, swayPhase;
        [Tooltip("Metres up and down it bobs, seconds per bob, and where in the bob it starts (radians).")]
        public float bob, bobPeriod, bobPhase;
        [Tooltip("The share each puff swells and shrinks by, each on its own slow cycle.")]
        public float breathe;
        public int seed;
        [Tooltip("Its centre's altitude where the ground doesn't lift it.")]
        public float altitude;
        [Tooltip("The lowest its centre may go along the path, every liftStep m from the upwind end: clears the ground.")]
        public float[] lift;
        public float liftStep;

        /// <summary>The flat unit vector across the wind, to its right.</summary>
        public Vector2 Across => new(wind.y, -wind.x);
    }

    /// <summary>
    /// A zone clouds stay out of: a capsule round a segment (a ball when both ends are the same point). A puff that
    /// drifts toward one shrinks smoothly, and is gone by the time its middle reaches the zone's edge, so it never pokes in.
    /// A bank nearing one it can <see cref="rideOver"/> (an approach lane) rises over it first, so it doesn't shrink at all.
    /// </summary>
    public readonly struct CloudKeepOut
    {
        public readonly Vector3 a, b;
        public readonly float radius;
        public readonly bool rideOver;

        public CloudKeepOut(Vector3 a, Vector3 b, float radius, bool rideOver = false)
        {
            this.a = a;
            this.b = b;
            this.radius = radius;
            this.rideOver = rideOver;
        }

        public CloudKeepOut(Vector3 center, float radius) : this(center, center, radius) { }

        /// <summary>How far (m) the point is from the segment seen from above, and the segment's height there.</summary>
        public float FlatDistance(Vector3 point, out float height)
        {
            Vector2 p = new(point.x, point.z), from = new(a.x, a.z), d = new Vector2(b.x, b.z) - from;
            float lengthSq = d.sqrMagnitude;
            float t = lengthSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - from, d) / lengthSq) : 0f;
            height = Mathf.Lerp(a.y, b.y, t);
            return Vector2.Distance(p, from + d * t);
        }

        /// <summary>How far (m) the point is outside the zone; negative inside.</summary>
        public float Distance(Vector3 point)
        {
            Vector3 d = b - a;
            float lengthSq = d.sqrMagnitude;
            float t = lengthSq > 1e-6f ? Mathf.Clamp01(Vector3.Dot(point - a, d) / lengthSq) : 0f;
            return Vector3.Distance(point, a + d * t) - radius;
        }
    }

    /// <summary>
    /// Where a drifting cloud bank is and what shape it is at a time on the shared clock: a pure function of its
    /// <see cref="CloudDrift"/>, the time and the keep-out zones, so every player agrees on where cover is with nothing to
    /// sync, and tests can step it over a whole match.
    /// </summary>
    public static class CloudMotion
    {
        /// <summary>Over this far (m, seen from above) before it's over a lane, a bank rises to clear it.</summary>
        public const float RideOverRamp = 400f;

        /// <summary>How far down its path (m from the middle, -reach to +reach) it is at <paramref name="time"/>.</summary>
        public static float Along(in CloudDrift d, double time)
        {
            double reach = d.reach;
            if (reach <= 0d)
                return d.start;
            double s = (d.start + reach + d.speed * time) % (2d * reach);
            if (s < 0d)
                s += 2d * reach;
            return (float)(s - reach);
        }

        /// <summary>
        /// 1 near the middle, falling to 0 over the last <see cref="CloudDrift.fade"/> m before the reach: gone by the time
        /// it starts again upwind (a bank on an outer lane spends longer out there).
        /// </summary>
        public static float Life(in CloudDrift d, Vector3 origin)
        {
            float left = d.reach - Vector2.Distance(new Vector2(origin.x, origin.z), d.middle);
            return d.fade > 0f ? Smooth(left / d.fade) : left > 0f ? 1f : 0f;
        }

        /// <summary>Seconds of full size it has left before it starts to shrink away downwind (0 while it's shrunk).</summary>
        public static float SecondsLeft(in CloudDrift d, double time)
        {
            float full = d.reach - d.fade;
            if (Mathf.Abs(d.lane) >= full)
                return 0f;
            float end = Mathf.Sqrt(full * full - d.lane * d.lane);
            return d.speed > 0f ? Mathf.Max(0f, (end - Along(d, time)) / d.speed) : float.PositiveInfinity;
        }

        /// <summary>The lowest its centre may be at <paramref name="along"/>, from the builder's <see cref="CloudDrift.lift"/>.</summary>
        public static float Lift(in CloudDrift d, float along)
        {
            if (d.lift == null || d.lift.Length == 0 || d.liftStep <= 0f)
                return float.NegativeInfinity;
            float i = Mathf.Clamp((along + d.reach) / d.liftStep, 0f, d.lift.Length - 1);
            int lo = Mathf.FloorToInt(i), hi = Mathf.Min(lo + 1, d.lift.Length - 1);
            return Mathf.Lerp(d.lift[lo], d.lift[hi], i - lo);
        }

        /// <summary>The bank's centre at <paramref name="time"/>.</summary>
        public static Vector3 Origin(in CloudDrift d, double time)
        {
            float along = Along(d, time);
            float across = d.lane + d.sway * Wave(time, d.swayPeriod, d.swayPhase);
            Vector2 xz = d.middle + d.wind * along + d.Across * across;
            float y = Mathf.Max(d.altitude, Lift(d, along)) + d.bob * Wave(time, d.bobPeriod, d.bobPhase);
            return new Vector3(xz.x, y, xz.y);
        }

        /// <summary>
        /// The bank at <paramref name="time"/>: writes its puffs (relative to the returned centre) into
        /// <paramref name="into"/>, drawn in toward the centre and shrunk as it fades at the ends of its path, each puff
        /// breathing, risen over the lanes it crosses (<see cref="RideOver"/>), and each puff shrunk out of the other
        /// <paramref name="keepOuts"/> it nears.
        /// </summary>
        public static Vector3 Pose(in CloudDrift d, IReadOnlyList<CloudPuff> rest, double time, IReadOnlyList<CloudKeepOut> keepOuts,
            CloudPuff[] into)
        {
            Vector3 origin = Origin(d, time);
            if (keepOuts != null)
                origin.y = RideOver(d, rest, origin, keepOuts);
            float life = Life(d, origin);
            for (int i = 0; i < rest.Count; i++)
            {
                Vector3 center = rest[i].center * life;
                Vector3 radii = rest[i].radii * (life * (1f + d.breathe * Breath(d.seed, i, time)));
                if (keepOuts != null && life > 0f)
                    radii *= KeepOutScale(origin + center, MaxRadius(radii), keepOuts);
                into[i] = new CloudPuff(center, radii);
            }
            return origin;
        }

        /// <summary>
        /// The height a bank at <paramref name="origin"/> rides at to clear the lanes (<see cref="CloudKeepOut.rideOver"/>):
        /// once it is near enough, seen from above, that a puff of it could shrink for the lane, every puff is high enough
        /// over the lane there not to; over the <see cref="RideOverRamp"/> m before that it rises smoothly. Never lower.
        /// </summary>
        public static float RideOver(in CloudDrift d, IReadOnlyList<CloudPuff> rest, Vector3 origin, IReadOnlyList<CloudKeepOut> keepOuts)
        {
            float reach = 0f, clearAbove = 0f, grow = 1f + d.breathe;
            for (int i = 0; i < rest.Count; i++)
            {
                float r = MaxRadius(rest[i].radii) * grow;
                // A puff shrinks within 2 r of a zone (KeepOutScale): keep every one that far off it.
                reach = Mathf.Max(reach, new Vector2(rest[i].center.x, rest[i].center.z).magnitude + 2f * r);
                clearAbove = Mathf.Max(clearAbove, 2f * r - rest[i].center.y);
            }
            float y = origin.y;
            for (int i = 0; i < keepOuts.Count; i++)
            {
                var k = keepOuts[i];
                if (!k.rideOver)
                    continue;
                float near = k.FlatDistance(origin, out float laneHeight) - reach - k.radius;
                float need = laneHeight + k.radius + clearAbove;
                if (need > origin.y && near < RideOverRamp)
                    y = Mathf.Max(y, Mathf.Lerp(origin.y, need, Smooth(1f - near / RideOverRamp)));
            }
            return y;
        }

        /// <summary>
        /// How much a puff of <paramref name="radius"/> centred at <paramref name="center"/> is shrunk by the zones: 1 when
        /// it's a radius or more clear of all of them, 0 once its centre reaches one. Its edge never crosses into a zone.
        /// </summary>
        public static float KeepOutScale(Vector3 center, float radius, IReadOnlyList<CloudKeepOut> keepOuts)
        {
            if (radius <= 0f)
                return 1f;
            float scale = 1f;
            for (int i = 0; i < keepOuts.Count && scale > 0f; i++)
                // Smooth(x) <= 1.125 x, so radius * Smooth(distance / 2 radius) stays inside the distance to the zone.
                scale = Mathf.Min(scale, Smooth(keepOuts[i].Distance(center) / (2f * radius)));
            return scale;
        }

        public static float MaxRadius(Vector3 radii) => Mathf.Max(radii.x, Mathf.Max(radii.y, radii.z));

        /// <summary>-1..1 on a cycle of <paramref name="period"/> seconds, starting at <paramref name="phase"/> radians.</summary>
        static float Wave(double time, float period, float phase) =>
            period > 0f ? Mathf.Sin((float)(time % period / period) * Mathf.PI * 2f + phase) : 0f;

        /// <summary>-1..1: puff <paramref name="index"/>'s own breathing cycle of 20 to 40 s.</summary>
        static float Breath(int seed, int index, double time)
        {
            uint h = (uint)(seed * 73856093) ^ (uint)((index + 1) * 19349663);
            h ^= h >> 13;
            h *= 0x5bd1e995;
            h ^= h >> 15;
            float period = 20f + (h & 0xffff) / 65535f * 20f;
            float phase = (h >> 16) / 65535f * Mathf.PI * 2f;
            return Wave(time, period, phase);
        }

        static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }
    }

    /// <summary>
    /// The zones drifting clouds keep out of, read from the level as it is now (the mode's airfields and lanes come and go
    /// with the match): home AA reach, so nobody can camp a home field from cover; every air spawn; landmark tops; and
    /// every approach lane leg, which banks rise over rather than dissolve. Gathered again every second or whenever the
    /// level's pieces change.
    /// </summary>
    public static class CloudSky
    {
        /// <summary>Clear room (m) kept round an air spawn and a landmark top, and either side of an approach lane.</summary>
        public const float SpawnRoom = 120f, LandmarkRoom = 120f, LaneRoom = 40f;

        static readonly List<CloudKeepOut> s_keepOuts = new();
        static float s_gatheredAt = float.NegativeInfinity;
        static (int fields, int landmarks, int lanes) s_gatheredFrom;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_keepOuts.Clear();
            s_gatheredAt = float.NegativeInfinity;
        }

        public static IReadOnlyList<CloudKeepOut> KeepOuts
        {
            get
            {
                var from = (Airfield.All.Count, Landmark.All.Count, ApproachLane.All.Count);
                float now = Time.time;
                if (from != s_gatheredFrom || now - s_gatheredAt >= 1f || now < s_gatheredAt)
                {
                    s_keepOuts.Clear();
                    Gather(s_keepOuts);
                    s_gatheredAt = now;
                    s_gatheredFrom = from;
                }
                return s_keepOuts;
            }
        }

        /// <summary>Adds every keep-out zone in the loaded level to <paramref name="into"/>.</summary>
        public static void Gather(List<CloudKeepOut> into)
        {
            foreach (var field in Airfield.All)
            {
                if (field.IsHome)
                    foreach (var gun in field.GetComponentsInChildren<AAGun>(true))
                        into.Add(new CloudKeepOut(gun.Pivot, gun.Stats.range));
                var spawn = field.AirSpawn;
                if (spawn != null)
                    into.Add(new CloudKeepOut(spawn.position, SpawnRoom));
            }
            foreach (var landmark in Landmark.All)
                into.Add(new CloudKeepOut(landmark.TopPosition, LandmarkRoom));
            foreach (var lane in ApproachLane.All)
                for (int i = 1; i < lane.Points.Count; i++)
                    into.Add(new CloudKeepOut(lane.Points[i - 1], lane.Points[i], LaneRoom, rideOver: true));
        }
    }
}
