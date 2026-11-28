using UnityEngine;

namespace WingingIt.World
{
    /// <summary>
    /// A closed polyline walked by distance: the cable car's cable, a boat's route. The last point joins back to the first.
    /// </summary>
    public static class LoopPath
    {
        /// <summary>Distance round the loop to each point, and the whole length last (one more value than points).</summary>
        public static float[] Measure(Vector3[] loop)
        {
            int n = loop.Length;
            var cumulative = new float[n + 1];
            for (int i = 0; i < n; i++)
                cumulative[i + 1] = cumulative[i] + Vector3.Distance(loop[i], loop[(i + 1) % n]);
            return cumulative;
        }

        /// <summary>
        /// The point <paramref name="distance"/> m round the loop (wrapped either way), and the direction of the leg it
        /// is on. Needs at least two points and a length.
        /// </summary>
        public static (Vector3 point, Vector3 direction) At(Vector3[] loop, float[] cumulative, float distance)
        {
            int n = loop.Length;
            distance = Mathf.Repeat(distance, cumulative[n]);
            // The leg i whose span holds the distance: cumulative[i] <= distance < cumulative[i + 1].
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (cumulative[mid] <= distance)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            Vector3 a = loop[lo], b = loop[(lo + 1) % n];
            float leg = cumulative[lo + 1] - cumulative[lo];
            float t = leg > 0f ? (distance - cumulative[lo]) / leg : 0f;
            return (Vector3.Lerp(a, b, t), (b - a).normalized);
        }
    }
}
