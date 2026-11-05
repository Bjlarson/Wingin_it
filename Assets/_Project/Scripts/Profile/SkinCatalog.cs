using System;
using System.Collections.Generic;
using UnityEngine;
using WingingIt.Flight;

namespace WingingIt.Profile
{
    /// <summary>
    /// Every plane skin on sale (see Design/development-plan.md#phase-9a--plane-skins-first-slice-decided-2026-11-03): its
    /// id, name, price and shop preview. A skin is a cross-class theme, bought once for all 4 classes. Lives in a Resources
    /// folder so the shop, <see cref="PlayerProfile"/> purchases and the network skin sync all find the same one.
    /// </summary>
    [CreateAssetMenu(menuName = "Winging It/Skin Catalog", fileName = "SkinCatalog")]
    public class SkinCatalog : ScriptableObject
    {
        /// <summary>Where <see cref="Current"/> loads it from (a Resources path).</summary>
        public const string ResourcePath = "SkinCatalog";

        [Serializable]
        public class Skin
        {
            [Tooltip("Saved in profiles and sent over the network: never rename one that's shipped.")]
            public string id;
            public string displayName;
            [Tooltip("Coins. 0 is a free skin, claimed in the shop like any other.")]
            [Min(0)] public int price;
            [Tooltip("Given free when the player finishes their first match, and hidden from the shop until then; never sold.")]
            public bool firstFlightReward;
            [Tooltip("Shop thumbnail. May be empty until the skin's textures are made.")]
            public Texture2D preview;
            [Tooltip("The theme painted for each class (ArtSource/Skins/build_skins.py). Filled by the plane prefab build.")]
            public ClassTexture[] textures;

            /// <summary>This skin's texture for <paramref name="stats"/>' class, or null (the factory finish).</summary>
            public Texture2D TextureFor(FlightStats stats)
            {
                if (stats == null || textures == null)
                    return null;
                foreach (var t in textures)
                    if (t.stats == stats)
                        return t.texture;
                return null;
            }
        }

        /// <summary>One class's texture of a skin: laid over the palette on the model's second UV set.</summary>
        [Serializable]
        public struct ClassTexture
        {
            public FlightStats stats;
            public Texture2D texture;
        }

        [Tooltip("Shop order. The default skin is always there, first, whether listed or not.")]
        [SerializeField] List<Skin> skins = new();

        static SkinCatalog s_current;
        static bool s_searched;
        Skin _fallbackDefault;

        /// <summary>The catalog from Resources/<see cref="ResourcePath"/> unless set (tests can swap it); never null.</summary>
        public static SkinCatalog Current
        {
            get
            {
                if (!s_searched)
                {
                    s_searched = true;
                    s_current = Resources.Load<SkinCatalog>(ResourcePath);
                    if (s_current == null)
                    {
                        Debug.LogWarning($"[Skins] No Resources/{ResourcePath} catalog: only the default skin exists");
                        s_current = CreateInstance<SkinCatalog>();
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

        /// <summary>For tests and builders: a catalog of these skins (not saved as an asset).</summary>
        public static SkinCatalog Create(IEnumerable<Skin> list)
        {
            var catalog = CreateInstance<SkinCatalog>();
            catalog.skins = new List<Skin>(list);
            return catalog;
        }

        /// <summary>The skins in shop order, the default first.</summary>
        public IReadOnlyList<Skin> Skins
        {
            get
            {
                var list = new List<Skin> { Default };
                foreach (var s in skins)
                    if (s != null && !string.IsNullOrEmpty(s.id) && s.id != PlayerProfile.DefaultSkinId && Find(s.id) == s)
                        list.Add(s);
                return list;
            }
        }

        /// <summary>The out-of-the-box skin: the listed one if there is one, else a free stand-in.</summary>
        public Skin Default => Find(PlayerProfile.DefaultSkinId)
            ?? (_fallbackDefault ??= new Skin { id = PlayerProfile.DefaultSkinId, displayName = "Factory", price = 0 });

        /// <summary>The skin with this id, or null if there's none (the first wins if an id is repeated).</summary>
        public Skin Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            foreach (var s in skins)
                if (s != null && s.id == id)
                    return s;
            return null;
        }

        /// <summary>The skin given for finishing a first match (<see cref="Skin.firstFlightReward"/>), or null if none is.</summary>
        public Skin FirstFlightReward
        {
            get
            {
                foreach (var s in Skins)
                    if (s.firstFlightReward)
                        return s;
                return null;
            }
        }

        /// <summary>
        /// The skins the shop shows <paramref name="profile"/>, in shop order: every skin but a reward the player hasn't
        /// earned yet (see <see cref="Skin.firstFlightReward"/>).
        /// </summary>
        public List<Skin> ShopSkins(PlayerProfile profile)
        {
            var list = new List<Skin>();
            foreach (var s in Skins)
                if (!s.firstFlightReward || (profile != null && profile.Owns(s.id)))
                    list.Add(s);
            return list;
        }

        /// <summary>
        /// A match finished: gives the player the first-flight skin if they don't have it yet (not equipped). Returns the
        /// skin given, or null if there's none to give.
        /// </summary>
        public Skin GrantFirstFlight(PlayerProfile profile)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            var reward = FirstFlightReward;
            if (reward == null || !profile.Grant(reward.id))
                return null;
            Debug.Log($"[Skins] first flight: '{reward.id}' unlocked");
            return reward;
        }

        public bool Contains(string id) => id == PlayerProfile.DefaultSkinId || Find(id) != null;

        /// <summary>
        /// The skin to draw for an id: the default for unknown ones (a save or a remote player from a newer build, or a
        /// skin since withdrawn), so nothing ever goes unpainted.
        /// </summary>
        public Skin Resolve(string id) => Find(id) ?? Default;

        /// <summary>Buys a catalog skin at its listed price: false for an unknown id, a reward skin, one already owned, or too few coins.</summary>
        public bool TryBuy(PlayerProfile profile, string id)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            var skin = id == PlayerProfile.DefaultSkinId ? Default : Find(id);
            return skin != null && !skin.firstFlightReward && profile.TryBuy(skin.id, Math.Max(0, skin.price));
        }

        /// <summary>Authoring mistakes, one line each (empty when the catalog is fine). Checked by a test on the shipped asset.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            var seen = new HashSet<string>();
            int rewards = 0;
            for (int i = 0; i < skins.Count; i++)
            {
                var s = skins[i];
                if (s == null || string.IsNullOrWhiteSpace(s.id))
                {
                    problems.Add($"Skin {i} has no id");
                    continue;
                }
                if (s.id != s.id.Trim() || s.id.ToLowerInvariant() != s.id)
                    problems.Add($"Skin id '{s.id}' should be lower case with no spaces round it");
                if (!seen.Add(s.id))
                    problems.Add($"Skin id '{s.id}' is listed twice");
                if (string.IsNullOrWhiteSpace(s.displayName))
                    problems.Add($"Skin '{s.id}' has no name");
                if (s.price < 0)
                    problems.Add($"Skin '{s.id}' has a negative price");
                if (s.id == PlayerProfile.DefaultSkinId && s.price != 0)
                    problems.Add("The default skin must be free");
                if (s.firstFlightReward)
                {
                    if (++rewards == 2)
                        problems.Add("More than one skin is the first-flight reward");
                    if (s.id == PlayerProfile.DefaultSkinId)
                        problems.Add("The default skin can't be the first-flight reward");
                    if (s.price != 0)
                        problems.Add($"Skin '{s.id}' is the first-flight reward, so it should have no price");
                }
            }
            return problems;
        }
    }
}
