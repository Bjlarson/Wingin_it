using System;
using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.Profile
{
    /// <summary>
    /// Every nose-art emblem on sale (Phase 9 cosmetics, Design/01-Game-Design/progression.md#nose-art-decided-2026-11-05):
    /// its id, name, price and its cell in the nose art atlas (ArtSource/Decals/build_decals.py). The plane shader lays the
    /// equipped one on both sides of the nose, over any skin, in its own colours and clear of the team zone. Lives in a
    /// Resources folder so the shop, the profile and the network sync all find the same one, like <see cref="TrailCatalog"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Winging It/Decal Catalog", fileName = "DecalCatalog")]
    public class DecalCatalog : ScriptableObject
    {
        /// <summary>Where <see cref="Current"/> loads it from (a Resources path).</summary>
        public const string ResourcePath = "DecalCatalog";

        [Serializable]
        public class Decal
        {
            [Tooltip("Saved in profiles and sent over the network: never rename one that's shipped.")]
            public string id;
            public string displayName;
            [Tooltip("Coins. 0 is a free emblem, claimed in the shop like any other.")]
            [Min(0)] public int price;
            [Tooltip("Its cell in the atlas, left to right, top row first (build_decals.py's EMBLEMS order). -1: none.")]
            public int cell = -1;

            /// <summary>The "no nose art" entry draws nothing.</summary>
            public bool IsNone => id == PlayerProfile.NoDecalId;
        }

        [Tooltip("ArtSource/Decals/build_decals.py's atlas: every emblem, flat colours with an ink outline, clear around.")]
        [SerializeField] Texture2D atlas;
        [Tooltip("The atlas's cells across and down (build_decals.py's CELLS_X, CELLS_Y).")]
        [SerializeField, Min(1)] int columns = 4, rows = 2;
        [Tooltip("Shop order. The no-emblem entry is always there, first, whether listed or not.")]
        [SerializeField] List<Decal> decals = new();

        static DecalCatalog s_current;
        static bool s_searched;
        Decal _fallbackNone;

        /// <summary>The catalog from Resources/<see cref="ResourcePath"/> unless set (tests can swap it); never null.</summary>
        public static DecalCatalog Current
        {
            get
            {
                if (!s_searched)
                {
                    s_searched = true;
                    s_current = Resources.Load<DecalCatalog>(ResourcePath);
                    if (s_current == null)
                    {
                        Debug.LogWarning($"[Decals] No Resources/{ResourcePath} catalog: no plane wears nose art");
                        s_current = CreateInstance<DecalCatalog>();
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

        /// <summary>For tests and builders: a catalog of these emblems on this atlas (not saved as an asset).</summary>
        public static DecalCatalog Create(IEnumerable<Decal> list, Texture2D atlas = null, int columns = 4, int rows = 2)
        {
            var catalog = CreateInstance<DecalCatalog>();
            catalog.decals = new List<Decal>(list);
            catalog.atlas = atlas;
            catalog.columns = Math.Max(1, columns);
            catalog.rows = Math.Max(1, rows);
            return catalog;
        }

        /// <summary>The nose art atlas (null in a catalog without one: nothing draws).</summary>
        public Texture2D Atlas => atlas;

        /// <summary>The emblems in shop order, "none" first.</summary>
        public IReadOnlyList<Decal> Decals
        {
            get
            {
                var list = new List<Decal> { None };
                foreach (var d in decals)
                    if (d != null && !string.IsNullOrEmpty(d.id) && !d.IsNone && Find(d.id) == d)
                        list.Add(d);
                return list;
            }
        }

        /// <summary>The out-of-the-box choice: no nose art.</summary>
        public Decal None => Find(PlayerProfile.NoDecalId)
            ?? (_fallbackNone ??= new Decal { id = PlayerProfile.NoDecalId, displayName = "No Emblem", price = 0, cell = -1 });

        /// <summary>The emblem with this id, or null if there's none (the first wins if an id is repeated).</summary>
        public Decal Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            foreach (var d in decals)
                if (d != null && d.id == id)
                    return d;
            return null;
        }

        /// <summary>The emblem to draw for an id: none for unknown ids (from a newer build, or since withdrawn).</summary>
        public Decal Resolve(string id) => Find(id) ?? None;

        /// <summary>Whether this emblem draws anything here: it has a cell inside the atlas.</summary>
        public bool Draws(Decal decal) =>
            decal != null && !decal.IsNone && atlas != null && decal.cell >= 0 && decal.cell < columns * rows;

        /// <summary>
        /// The emblem's cell in atlas UV (v from the bottom): its offset in xy and size in zw, as the shader's _DecalRect.
        /// </summary>
        public Vector4 CellRect(Decal decal)
        {
            int cell = decal != null ? Math.Max(0, decal.cell) : 0;
            int col = cell % columns, row = cell / columns;
            float w = 1f / columns, h = 1f / rows;
            return new Vector4(col * w, 1f - (row + 1) * h, w, h);
        }

        /// <summary>Buys a catalog emblem at its listed price: false for an unknown id, one already owned, or too few coins.</summary>
        public bool TryBuy(PlayerProfile profile, string id)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            var decal = id == PlayerProfile.NoDecalId ? None : Find(id);
            return decal != null && profile.TryBuyDecal(decal.id, Math.Max(0, decal.price));
        }

        /// <summary>Authoring mistakes, one line each (empty when the catalog is fine). Checked by a test on the shipped asset.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            var seen = new HashSet<string>();
            var cells = new Dictionary<int, string>();
            for (int i = 0; i < decals.Count; i++)
            {
                var d = decals[i];
                if (d == null || string.IsNullOrWhiteSpace(d.id))
                {
                    problems.Add($"Emblem {i} has no id");
                    continue;
                }
                if (d.id != d.id.Trim() || d.id.ToLowerInvariant() != d.id)
                    problems.Add($"Emblem id '{d.id}' should be lower case with no spaces round it");
                if (!seen.Add(d.id))
                    problems.Add($"Emblem id '{d.id}' is listed twice");
                if (string.IsNullOrWhiteSpace(d.displayName))
                    problems.Add($"Emblem '{d.id}' has no name");
                if (d.price < 0)
                    problems.Add($"Emblem '{d.id}' has a negative price");
                if (d.IsNone)
                {
                    if (d.price != 0 || d.cell >= 0)
                        problems.Add("The no-emblem entry must be free and draw nothing");
                    continue;
                }
                if (d.cell < 0 || d.cell >= columns * rows)
                    problems.Add($"Emblem '{d.id}' has cell {d.cell}, outside the {columns} x {rows} atlas");
                else if (cells.TryGetValue(d.cell, out var other))
                    problems.Add($"Emblems '{other}' and '{d.id}' share cell {d.cell}");
                else
                    cells[d.cell] = d.id;
            }
            if (atlas == null && decals.Exists(d => d != null && !d.IsNone))
                problems.Add("No nose art atlas: run ArtSource/Decals/build_decals.py, then DecalCatalogBuilder.Build()");
            return problems;
        }
    }
}
