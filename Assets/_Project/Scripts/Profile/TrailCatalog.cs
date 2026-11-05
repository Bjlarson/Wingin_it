using System;
using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.Profile
{
    /// <summary>
    /// Every smoke trail on sale (Phase 9 cosmetics, Design/01-Game-Design/progression.md#cosmetics): its id, name,
    /// price and colours. A trail streams from the tail of a healthy plane in flight and stops once it's damaged, so
    /// damage smoke always wins (art-direction.md, readability). Lives in a Resources folder so the shop, the profile
    /// and the network trail sync all find the same one, like <see cref="SkinCatalog"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Winging It/Trail Catalog", fileName = "TrailCatalog")]
    public class TrailCatalog : ScriptableObject
    {
        /// <summary>Where <see cref="Current"/> loads it from (a Resources path).</summary>
        public const string ResourcePath = "TrailCatalog";

        /// <summary>
        /// A trail's colours must be at least this saturated (HSV), so no trail is white, grey or black: those read as
        /// damage smoke.
        /// </summary>
        public const float MinSaturation = 0.35f;

        [Serializable]
        public class Trail
        {
            [Tooltip("Saved in profiles and sent over the network: never rename one that's shipped.")]
            public string id;
            public string displayName;
            [Tooltip("Coins. 0 is a free trail, claimed in the shop like any other.")]
            [Min(0)] public int price;
            [Tooltip("Painted in the plane's team colour instead of the gradient's colours (the alpha still fades it out).")]
            public bool teamTinted;
            [Tooltip("Colour along the trail, from the tail (0) to its far end (1). Every colour key must be saturated.")]
            public Gradient colors = new();

            /// <summary>The "no trail" entry draws nothing.</summary>
            public bool IsNone => id == PlayerProfile.NoTrailId;
        }

        [Tooltip("The trail material: unlit, transparent, using vertex colour (the trail's gradient).")]
        [SerializeField] Material material;
        [Tooltip("Shop order. The no-trail entry is always there, first, whether listed or not.")]
        [SerializeField] List<Trail> trails = new();

        static TrailCatalog s_current;
        static bool s_searched;
        Trail _fallbackNone;

        /// <summary>The catalog from Resources/<see cref="ResourcePath"/> unless set (tests can swap it); never null.</summary>
        public static TrailCatalog Current
        {
            get
            {
                if (!s_searched)
                {
                    s_searched = true;
                    s_current = Resources.Load<TrailCatalog>(ResourcePath);
                    if (s_current == null)
                    {
                        Debug.LogWarning($"[Trails] No Resources/{ResourcePath} catalog: no trails exist");
                        s_current = CreateInstance<TrailCatalog>();
                    }
                }
                return s_current;
            }
            set
            {
                s_current = value;
                s_searched = value != null;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_current = null;
            s_searched = false;
        }

        /// <summary>For tests and builders: a catalog of these trails (not saved as an asset).</summary>
        public static TrailCatalog Create(IEnumerable<Trail> list, Material material = null)
        {
            var catalog = CreateInstance<TrailCatalog>();
            catalog.trails = new List<Trail>(list);
            catalog.material = material;
            return catalog;
        }

        /// <summary>What every trail is drawn with (null: trails can't be drawn).</summary>
        public Material Material => material;

        /// <summary>The trails in shop order, "no trail" first.</summary>
        public IReadOnlyList<Trail> Trails
        {
            get
            {
                var list = new List<Trail> { None };
                foreach (var t in trails)
                    if (t != null && !string.IsNullOrEmpty(t.id) && t.id != PlayerProfile.NoTrailId && Find(t.id) == t)
                        list.Add(t);
                return list;
            }
        }

        /// <summary>The out-of-the-box choice: no trail at all.</summary>
        public Trail None => Find(PlayerProfile.NoTrailId)
            ?? (_fallbackNone ??= new Trail { id = PlayerProfile.NoTrailId, displayName = "No Trail", price = 0 });

        /// <summary>The trail with this id, or null if there's none (the first wins if an id is repeated).</summary>
        public Trail Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            foreach (var t in trails)
                if (t != null && t.id == id)
                    return t;
            return null;
        }

        /// <summary>The trail to draw for an id: none for unknown ones (from a newer build, or since withdrawn).</summary>
        public Trail Resolve(string id) => Find(id) ?? None;

        /// <summary>Buys a catalog trail at its listed price: false for an unknown id, one already owned, or too few coins.</summary>
        public bool TryBuy(PlayerProfile profile, string id)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            var trail = id == PlayerProfile.NoTrailId ? None : Find(id);
            return trail != null && profile.TryBuyTrail(trail.id, Math.Max(0, trail.price));
        }

        /// <summary>Authoring mistakes, one line each (empty when the catalog is fine). Checked by a test on the shipped asset.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            var seen = new HashSet<string>();
            for (int i = 0; i < trails.Count; i++)
            {
                var t = trails[i];
                if (t == null || string.IsNullOrWhiteSpace(t.id))
                {
                    problems.Add($"Trail {i} has no id");
                    continue;
                }
                if (t.id != t.id.Trim() || t.id.ToLowerInvariant() != t.id)
                    problems.Add($"Trail id '{t.id}' should be lower case with no spaces round it");
                if (!seen.Add(t.id))
                    problems.Add($"Trail id '{t.id}' is listed twice");
                if (string.IsNullOrWhiteSpace(t.displayName))
                    problems.Add($"Trail '{t.id}' has no name");
                if (t.price < 0)
                    problems.Add($"Trail '{t.id}' has a negative price");
                if (t.IsNone)
                {
                    if (t.price != 0)
                        problems.Add("The no-trail entry must be free");
                    continue;
                }
                if (t.teamTinted)
                    continue;
                var keys = t.colors?.colorKeys;
                if (keys == null || keys.Length == 0)
                {
                    problems.Add($"Trail '{t.id}' has no colours");
                    continue;
                }
                foreach (var k in keys)
                {
                    Color.RGBToHSV(k.color, out _, out float s, out _);
                    if (s < MinSaturation)
                    {
                        problems.Add($"Trail '{t.id}' has a grey, white or black colour ({k.color}): that reads as damage smoke");
                        break;
                    }
                }
            }
            return problems;
        }
    }
}
