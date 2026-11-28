using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using WingingIt.Effects;
using WingingIt.Profile;

namespace WingingIt.Editor
{
    /// <summary>
    /// Builds the shoot-down blast launch set (Phase 9 cosmetics): Resources/ExplosionCatalog with every blast, the effect
    /// it plays, its shop swatch and its price. The effects themselves are VFX prefabs (<see cref="VfxBuilder"/>).
    /// Re-running it rewrites the asset, so edit the list here, not the asset. Run from the Editor with
    /// <c>WingingIt.Editor.ExplosionCatalogBuilder.Build()</c>.
    /// </summary>
    public static class ExplosionCatalogBuilder
    {
        const string CatalogPath = FlightTestSceneBuilder.Root + "/Resources/" + ExplosionCatalog.ResourcePath + ".asset";

        /// <summary>
        /// The launch set in shop order, prices provisional (decided 2026-11-05, on the skins' and trails' scale: the
        /// cheapest in ~4 matches, Fireworks, the showpiece, in ~12). Since 2026-11-26 the default ("classic", id kept
        /// for saved profiles) is the cartoon cloud burst, and the old fiery one is a free pick, "Fireball".
        /// </summary>
        static IEnumerable<ExplosionCatalog.Explosion> LaunchSet()
        {
            yield return Make(PlayerProfile.DefaultExplosionId, "Cartoon", 0, VfxKind.ExplosionPlane, "FFFFFF", "F1F7FF", "FFB21E", "FF5E1A", "2F7DF6");
            yield return Make("team", "Team Colors", 0, VfxKind.BlastTeam);
            yield return Make("fireball", "Fireball", 0, VfxKind.BlastFireball, "FFE9A0", "FF8C1E", "3A3A40");
            yield return Make("poof", "Poof", 400, VfxKind.BlastPoof, "FFFFFF", "FFC8E6", "C3E1FF", "FFF5B9");
            yield return Make("feathers", "Pillow Fight", 500, VfxKind.BlastFeathers, "FFFFFF", "F4F2EC", "2F7DF6", "C3E1FF");
            yield return Make("kapow", "Kapow", 700, VfxKind.BlastKapow, "FFC93A", "F2463C", "FFFFFF", "FF8C1E");
            yield return Make("zap", "Zap", 800, VfxKind.BlastZap, "2F7DF6", "8FE3FF", "FFC93A", "FFFFFF");
            yield return Make("confetti", "Confetti", 600, VfxKind.BlastConfetti, "FF3C5A", "FFE632", "46DC50", "32C8FF", "A050FF", "FF5AC8");
            yield return Make("fireworks", "Fireworks", 1200, VfxKind.BlastFireworks, "FF3C5A", "FFE632", "32C8FF", "A050FF", "FF5AC8", "46DC50");
        }

        static ExplosionCatalog.Explosion Make(string id, string name, int price, VfxKind effect, params string[] hex)
        {
            var swatch = new Color[hex.Length];
            for (int i = 0; i < hex.Length; i++)
                ColorUtility.TryParseHtmlString("#" + hex[i], out swatch[i]);
            return new ExplosionCatalog.Explosion { id = id, displayName = name, price = price, effect = effect, swatch = swatch };
        }

        public static bool Build()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ExplosionCatalog>(CatalogPath);
            var fresh = ExplosionCatalog.Create(LaunchSet());
            if (catalog == null)
            {
                fresh.name = ExplosionCatalog.ResourcePath;
                AssetDatabase.CreateAsset(fresh, CatalogPath);
                catalog = fresh;
            }
            else
            {
                EditorUtility.CopySerialized(fresh, catalog);
                catalog.name = ExplosionCatalog.ResourcePath;
                Object.DestroyImmediate(fresh);
            }
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            var problems = catalog.Validate();
            foreach (var p in problems)
                Debug.LogError($"[Explosions] {p}");
            Debug.Log($"[Winging It] Built {CatalogPath}: {catalog.Explosions.Count} blasts");
            return problems.Count == 0;
        }
    }
}
