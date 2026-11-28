using UnityEditor;
using UnityEngine;
using WingingIt.World;

namespace WingingIt.Editor
{
    /// <summary>
    /// The supply drop's crate (Resources/SupplyCrate.prefab, a <see cref="SupplyCrate"/>): a 1.8 m wooden box with two
    /// dark straps round it, under the pilot's parachute (Prefabs/Pilot/Parachute.prefab, painted yellow and white at
    /// runtime). No colliders: planes fly through it. Build the pilot prefabs first.
    /// </summary>
    public static class SupplyCrateBuilder
    {
        internal const string PrefabPath = FlightTestSceneBuilder.Root + "/Resources/" + SupplyCrate.ResourcePath + ".prefab";
        const float Size = 1.8f;
        const float RiserHeight = Size + 0.35f;

        [MenuItem("Winging It/Build Supply Crate")]
        public static bool Build()
        {
            var chutePrefab = AssetDatabase.LoadAssetAtPath<PilotParachute>(PilotModels.ParachutePrefabPath);
            if (chutePrefab == null)
            {
                Debug.LogWarning($"[Winging It] No {PilotModels.ParachutePrefabPath}: build the pilot prefabs first");
                return false;
            }
            var wood = FlightTestSceneBuilder.Materials.Mat("Supply_Crate", new Color(0.62f, 0.46f, 0.27f), smoothness: 0.05f);
            var strap = FlightTestSceneBuilder.Materials.Mat("Supply_Strap", new Color(0.18f, 0.2f, 0.19f), smoothness: 0.2f);

            var root = new GameObject("Supply Crate");
            Box("Crate", root.transform, new Vector3(0f, Size / 2f, 0f), Vector3.one * Size, wood);
            Box("Strap X", root.transform, new Vector3(0f, Size / 2f, 0f), new Vector3(Size + 0.04f, Size + 0.04f, 0.2f), strap);
            Box("Strap Z", root.transform, new Vector3(0f, Size / 2f, 0f), new Vector3(0.2f, Size + 0.04f, Size + 0.04f), strap);

            var chute = (PilotParachute)PrefabUtility.InstantiatePrefab(chutePrefab, root.transform);
            chute.transform.localPosition = Vector3.up * RiserHeight;
            root.AddComponent<SupplyCrate>().Configure(chute, RiserHeight);

            FlightTestSceneBuilder.EnsureFolder(FlightTestSceneBuilder.Root + "/Resources");
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"[Winging It] Built {PrefabPath}");
            return true;
        }

        static void Box(string name, Transform parent, Vector3 position, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = size;
            box.GetComponent<Renderer>().sharedMaterial = material;
            box.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }
    }
}
