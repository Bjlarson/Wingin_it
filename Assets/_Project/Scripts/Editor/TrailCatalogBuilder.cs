using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using WingingIt.Profile;

namespace WingingIt.Editor
{
    /// <summary>
    /// Builds the smoke trail launch set (Phase 9 cosmetics): a soft-edged ribbon texture, the unlit transparent trail
    /// material and Resources/TrailCatalog with every trail, its colours and price. Re-running it rewrites all three, so
    /// edit the list here, not the asset. Run from the Editor with <c>WingingIt.Editor.TrailCatalogBuilder.Build()</c>.
    /// </summary>
    public static class TrailCatalogBuilder
    {
        const string TexturePath = FlightTestSceneBuilder.TexturesFolder + "/FX_TrailSoft.png";
        const string MaterialPath = FlightTestSceneBuilder.MaterialsFolder + "/FX_CosmeticTrail.mat";
        const string CatalogPath = FlightTestSceneBuilder.Root + "/Resources/" + TrailCatalog.ResourcePath + ".asset";

        /// <summary>
        /// The launch set in shop order, prices provisional (decided 2026-11-04 alongside the skins': the cheapest in
        /// ~2 matches, Rainbow, the showpiece, in ~15). No trail is white, grey or black: those read as damage smoke.
        /// </summary>
        static IEnumerable<TrailCatalog.Trail> LaunchSet()
        {
            yield return new TrailCatalog.Trail { id = PlayerProfile.NoTrailId, displayName = "No Trail", price = 0 };
            yield return new TrailCatalog.Trail { id = "team", displayName = "Team Colors", price = 0, teamTinted = true, colors = Fade() };
            yield return Make("bubblegum", "Bubblegum", 300, "FF6EC7", "B57CFF");
            yield return Make("lime", "Lime", 300, "C8FF3C", "3CDC64");
            yield return Make("ocean", "Ocean", 400, "3CE6FF", "2864FF");
            yield return Make("afterburner", "Afterburner", 700, "FFE03C", "FF8C1E", "FF3C28");
            yield return Make("sunset", "Sunset", 700, "FFAA3C", "FF4F8B", "8C3CFF");
            yield return Make("rainbow", "Rainbow", 1500, "FF3C3C", "FF9B28", "FFE632", "46DC50", "3C8CFF", "A050FF");
        }

        static TrailCatalog.Trail Make(string id, string name, int price, params string[] hex)
        {
            var keys = new GradientColorKey[hex.Length];
            for (int i = 0; i < hex.Length; i++)
            {
                ColorUtility.TryParseHtmlString("#" + hex[i], out var c);
                keys[i] = new GradientColorKey(c, hex.Length == 1 ? 0f : i / (hex.Length - 1f));
            }
            var g = Fade();
            g.SetKeys(keys, g.alphaKeys);
            return new TrailCatalog.Trail { id = id, displayName = name, price = price, colors = g };
        }

        /// <summary>Thick at the tail, thinning out over the far half.</summary>
        static Gradient Fade()
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.75f, 0.45f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        public static bool Build()
        {
            var texture = BuildTexture();
            var material = BuildMaterial(texture);
            var catalog = AssetDatabase.LoadAssetAtPath<TrailCatalog>(CatalogPath);
            var fresh = TrailCatalog.Create(LaunchSet(), material);
            if (catalog == null)
            {
                fresh.name = TrailCatalog.ResourcePath;
                AssetDatabase.CreateAsset(fresh, CatalogPath);
                catalog = fresh;
            }
            else
            {
                EditorUtility.CopySerialized(fresh, catalog);
                catalog.name = TrailCatalog.ResourcePath;
                Object.DestroyImmediate(fresh);
            }
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            var problems = catalog.Validate();
            foreach (var p in problems)
                Debug.LogError($"[Trails] {p}");
            Debug.Log($"[Winging It] Built {CatalogPath}: {catalog.Trails.Count} trails");
            return problems.Count == 0;
        }

        /// <summary>White, opaque down the middle and fading softly to both edges (across the ribbon: V).</summary>
        static Texture2D BuildTexture()
        {
            const int w = 8, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float v = Mathf.Abs((y + 0.5f) / h * 2f - 1f); // 0 in the middle, 1 at the edges
                float a = 1f - Mathf.SmoothStep(0.35f, 1f, v);
                for (int x = 0; x < w; x++)
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            File.WriteAllBytes(TexturePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(TexturePath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
        }

        /// <summary>Unlit, alpha-blended, no depth write: the soft texture times the trail's vertex colour.</summary>
        static Material BuildMaterial(Texture2D texture)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(mat, MaterialPath);
            }
            mat.SetTexture("_BaseMap", texture);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Surface", 1f); // transparent
            mat.SetFloat("_Blend", 0f);   // alpha
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
