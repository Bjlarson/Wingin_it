using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using WingingIt.Profile;

namespace WingingIt.Editor
{
    /// <summary>
    /// Builds the nose art launch set (Phase 9 cosmetics): imports ArtSource/Decals/build_decals.py's atlas for the plane
    /// shader and writes Resources/DecalCatalog with every emblem, its atlas cell and its price. Re-running it rewrites the
    /// asset, so edit the list here, not the asset. Run from the Editor with <c>WingingIt.Editor.DecalCatalogBuilder.Build()</c>.
    /// </summary>
    public static class DecalCatalogBuilder
    {
        const string CatalogPath = FlightTestSceneBuilder.Root + "/Resources/" + DecalCatalog.ResourcePath + ".asset";
        internal const string AtlasPath = FlightTestSceneBuilder.TexturesFolder + "/Decals/NoseArt.png";
        /// <summary>build_decals.py's CELLS_X, CELLS_Y.</summary>
        const int Columns = 4, Rows = 2;

        /// <summary>
        /// The launch set in shop order, prices provisional (decided 2026-11-05, on the skins', trails' and blasts' scale:
        /// the cheapest in ~3 matches, the Crown, the showpiece, in ~12). Cells follow build_decals.py's EMBLEMS.
        /// </summary>
        static IEnumerable<DecalCatalog.Decal> LaunchSet()
        {
            yield return Make(PlayerProfile.NoDecalId, "No Emblem", 0, -1);
            yield return Make("star", "Lucky Star", 0, 0);
            yield return Make("skull", "Jolly Roger", 300, 1);
            yield return Make("bolt", "Lightning", 300, 2);
            yield return Make("bomb", "Cartoon Bomb", 400, 3);
            yield return Make("ace", "Ace of Spades", 700, 4);
            yield return Make("heart", "Winged Heart", 700, 5);
            yield return Make("crown", "Crown", 1200, 6);
        }

        static DecalCatalog.Decal Make(string id, string name, int price, int cell) =>
            new() { id = id, displayName = name, price = price, cell = cell };

        public static bool Build()
        {
            var atlas = ImportAtlas();
            if (atlas == null)
                Debug.LogWarning($"[Decals] {AtlasPath} is missing: run ArtSource/Decals/build_decals.py");
            var catalog = AssetDatabase.LoadAssetAtPath<DecalCatalog>(CatalogPath);
            var fresh = DecalCatalog.Create(LaunchSet(), atlas, Columns, Rows);
            if (catalog == null)
            {
                fresh.name = DecalCatalog.ResourcePath;
                AssetDatabase.CreateAsset(fresh, CatalogPath);
                catalog = fresh;
            }
            else
            {
                EditorUtility.CopySerialized(fresh, catalog);
                catalog.name = DecalCatalog.ResourcePath;
                Object.DestroyImmediate(fresh);
            }
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            var problems = catalog.Validate();
            foreach (var p in problems)
                Debug.LogError($"[Decals] {p}");
            Debug.Log($"[Winging It] Built {CatalogPath}: {catalog.Decals.Count} emblems");
            return problems.Count == 0;
        }

        /// <summary>
        /// The atlas: filtered and mipmapped, clamped, sRGB, alpha as drawn. Each emblem keeps a clear margin in its cell,
        /// so filtering and the first mips don't bleed a neighbour in.
        /// </summary>
        static Texture2D ImportAtlas()
        {
            AssetDatabase.ImportAsset(AtlasPath);
            if (AssetImporter.GetAtPath(AtlasPath) is not TextureImporter importer)
                return null;
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
        }
    }
}
