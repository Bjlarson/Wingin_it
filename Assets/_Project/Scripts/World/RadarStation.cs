using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.World
{
    /// <summary>
    /// A radar station objective (Design/02-Mechanics/objectives.md#radar-stations-built-2026-10-31), on the Summit
    /// Radar landmark: its foot is the capture zone's floor, and while a team owns it, every enemy within
    /// <see cref="RevealRadius"/> shows on that team's radar (<see cref="Reveals"/>, read by
    /// <c>PlaneAbility.IsRevealedTo</c>). Neutral, and only scenery, outside a mode that plays it: the match's
    /// <c>RadarWorld</c> sets the owner.
    /// </summary>
    public class RadarStation : MonoBehaviour
    {
        public const int Neutral = -1;

        static readonly List<RadarStation> s_all = new();

        /// <summary>Every enabled station in the loaded scenes.</summary>
        public static IReadOnlyList<RadarStation> All => s_all;

        [SerializeField] string displayName = "Summit Radar";

        public string DisplayName => displayName;
        /// <summary>The station's foot, on the summit: the capture zone's floor and the centre of what it sees.</summary>
        public Vector3 Position => transform.position;
        /// <summary>The owning team, or <see cref="Neutral"/>.</summary>
        public int Owner { get; private set; } = Neutral;
        /// <summary>How far the owner sees (m, flat); 0 while neutral.</summary>
        public float RevealRadius { get; private set; }

        void OnEnable() => s_all.Add(this);
        void OnDisable() => s_all.Remove(this);

        public void Configure(string name) => displayName = name;

        /// <summary>Hands the station to <paramref name="team"/> (or back to <see cref="Neutral"/>), seeing <paramref name="radius"/> m.</summary>
        public void SetOwner(int team, float radius)
        {
            Owner = team;
            RevealRadius = team == Neutral ? 0f : radius;
        }

        /// <summary>True if a station <paramref name="team"/> owns sees a plane at <paramref name="position"/>.</summary>
        public static bool Reveals(Vector3 position, int team)
        {
            if (team < 0)
                return false;
            foreach (var s in s_all)
            {
                if (s.Owner != team || s.RevealRadius <= 0f)
                    continue;
                Vector3 d = position - s.Position;
                if (d.x * d.x + d.z * d.z <= s.RevealRadius * s.RevealRadius)
                    return true;
            }
            return false;
        }
    }
}
