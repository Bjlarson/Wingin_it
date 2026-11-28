using System;
using System.Collections.Generic;
using UnityEngine;
using WingingIt.Effects;

namespace WingingIt.Profile
{
    /// <summary>
    /// Every shoot-down blast on sale (Phase 9 cosmetics, Design/01-Game-Design/progression.md#destruction-effects-decided-2026-11-05):
    /// its id, name, price and the effect it plays in place of the usual explosion when the plane is shot down in mid-air.
    /// Everyone sees it, and the wreck still falls smoking and burning out of it, so the kill always reads. Lives in a
    /// Resources folder so the shop, the profile and the network sync all find the same one, like <see cref="TrailCatalog"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Winging It/Explosion Catalog", fileName = "ExplosionCatalog")]
    public class ExplosionCatalog : ScriptableObject
    {
        /// <summary>Where <see cref="Current"/> loads it from (a Resources path).</summary>
        public const string ResourcePath = "ExplosionCatalog";

        /// <summary>The effects a blast may play: the usual shoot-down or one of the cosmetic blasts (never a hit or a loop).</summary>
        public static readonly VfxKind[] Effects =
        {
            VfxKind.ExplosionPlane, VfxKind.BlastConfetti, VfxKind.BlastPoof, VfxKind.BlastFireworks, VfxKind.BlastTeam,
            VfxKind.BlastFireball, VfxKind.BlastKapow, VfxKind.BlastZap, VfxKind.BlastFeathers,
        };

        [Serializable]
        public class Explosion
        {
            [Tooltip("Saved in profiles and sent over the network: never rename one that's shipped.")]
            public string id;
            public string displayName;
            [Tooltip("Coins. 0 is a free blast, claimed in the shop like any other.")]
            [Min(0)] public int price;
            [Tooltip("What plays when the plane is shot down in mid-air.")]
            public VfxKind effect = VfxKind.ExplosionPlane;
            [Tooltip("The shop tile's burst of colour (a team blast shows the team colours instead).")]
            public Color[] swatch = Array.Empty<Color>();

            /// <summary>Its clouds and shock ring are painted in the plane's team colour.</summary>
            public bool TeamTinted => effect == VfxKind.BlastTeam;

            /// <summary>The usual explosion (the cartoon cloud burst), every plane's out of the box.</summary>
            public bool IsDefault => id == PlayerProfile.DefaultExplosionId;
        }

        [Tooltip("Shop order. The usual explosion is always there, first, whether listed or not.")]
        [SerializeField] List<Explosion> explosions = new();

        static ExplosionCatalog s_current;
        static bool s_searched;
        Explosion _fallbackDefault;

        /// <summary>The catalog from Resources/<see cref="ResourcePath"/> unless set (tests can swap it); never null.</summary>
        public static ExplosionCatalog Current
        {
            get
            {
                if (!s_searched)
                {
                    s_searched = true;
                    s_current = Resources.Load<ExplosionCatalog>(ResourcePath);
                    if (s_current == null)
                    {
                        Debug.LogWarning($"[Explosions] No Resources/{ResourcePath} catalog: every plane blows up the usual way");
                        s_current = CreateInstance<ExplosionCatalog>();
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

        /// <summary>For tests and builders: a catalog of these blasts (not saved as an asset).</summary>
        public static ExplosionCatalog Create(IEnumerable<Explosion> list)
        {
            var catalog = CreateInstance<ExplosionCatalog>();
            catalog.explosions = new List<Explosion>(list);
            return catalog;
        }

        /// <summary>The blasts in shop order, the usual one first.</summary>
        public IReadOnlyList<Explosion> Explosions
        {
            get
            {
                var list = new List<Explosion> { Default };
                foreach (var e in explosions)
                    if (e != null && !string.IsNullOrEmpty(e.id) && !e.IsDefault && Find(e.id) == e)
                        list.Add(e);
                return list;
            }
        }

        /// <summary>The out-of-the-box blast: the usual shoot-down explosion.</summary>
        public Explosion Default => Find(PlayerProfile.DefaultExplosionId)
            ?? (_fallbackDefault ??= new Explosion { id = PlayerProfile.DefaultExplosionId, displayName = "Cartoon", price = 0 });

        /// <summary>The blast with this id, or null if there's none (the first wins if an id is repeated).</summary>
        public Explosion Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            foreach (var e in explosions)
                if (e != null && e.id == id)
                    return e;
            return null;
        }

        /// <summary>The blast to play for an id: the usual one for unknown ids (from a newer build, or since withdrawn).</summary>
        public Explosion Resolve(string id) => Find(id) ?? Default;

        /// <summary>Buys a catalog blast at its listed price: false for an unknown id, one already owned, or too few coins.</summary>
        public bool TryBuy(PlayerProfile profile, string id)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            var blast = id == PlayerProfile.DefaultExplosionId ? Default : Find(id);
            return blast != null && profile.TryBuyExplosion(blast.id, Math.Max(0, blast.price));
        }

        /// <summary>Authoring mistakes, one line each (empty when the catalog is fine). Checked by a test on the shipped asset.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            var seen = new HashSet<string>();
            for (int i = 0; i < explosions.Count; i++)
            {
                var e = explosions[i];
                if (e == null || string.IsNullOrWhiteSpace(e.id))
                {
                    problems.Add($"Blast {i} has no id");
                    continue;
                }
                if (e.id != e.id.Trim() || e.id.ToLowerInvariant() != e.id)
                    problems.Add($"Blast id '{e.id}' should be lower case with no spaces round it");
                if (!seen.Add(e.id))
                    problems.Add($"Blast id '{e.id}' is listed twice");
                if (string.IsNullOrWhiteSpace(e.displayName))
                    problems.Add($"Blast '{e.id}' has no name");
                if (e.price < 0)
                    problems.Add($"Blast '{e.id}' has a negative price");
                if (Array.IndexOf(Effects, e.effect) < 0)
                    problems.Add($"Blast '{e.id}' plays {e.effect}, which isn't a shoot-down blast");
                if (e.IsDefault && (e.price != 0 || e.effect != VfxKind.ExplosionPlane))
                    problems.Add("The default blast must be free and play the usual explosion");
            }
            return problems;
        }
    }
}
