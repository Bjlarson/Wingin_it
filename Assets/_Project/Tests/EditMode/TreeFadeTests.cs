using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace WingingIt.Tests
{
    /// <summary>
    /// The tree billboard shader fades each tree out short of the distance its LOD group culls it at, working that
    /// distance out from its material's _CullReach: it has to match the group (size over the last LOD's screen share).
    /// </summary>
    public class TreeFadeTests
    {
        [Test]
        public void EveryTreeBillboard_KnowsWhereItsLodGroupCullsIt()
        {
            int checkedCount = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_Project/Prefabs/Nature", "Assets/_Project/Prefabs/MapPacks" }))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (!prefab.TryGetComponent(out LODGroup group))
                    continue;
                var lods = group.GetLODs();
                var billboard = lods[lods.Length - 1].renderers[0].sharedMaterial;
                if (billboard.shader.name != "Winging It/Tree Billboard")
                    continue;
                Assert.AreEqual(LODFadeMode.CrossFade, group.fadeMode, prefab.name + " swaps without a cross-fade");
                float reach = group.size / lods[lods.Length - 1].screenRelativeTransitionHeight;
                Assert.AreEqual(reach, billboard.GetFloat("_CullReach"), reach * 1e-3f, prefab.name);
                checkedCount++;
            }
            Assert.That(checkedCount, Is.GreaterThan(10), "tree prefabs not built");
        }
    }
}
