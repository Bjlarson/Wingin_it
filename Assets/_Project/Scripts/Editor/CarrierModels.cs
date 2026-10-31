using UnityEngine;

namespace WingingIt.Editor
{
    /// <summary>
    /// The carrier pack (ArtSource/Carrier/build_carrier.py → Art/Models/Carrier/Carrier.fbx): the flight deck with its
    /// paint, the deck-edge lift, the hull (and its collider), the foam round it, the repair pad, the island (and its
    /// collider) with its turning radar, the AA sponsons the airfield pack's gun mounts on, and the deck props, one
    /// object each on the shared plane materials. <see cref="Load"/> returns null when the FBX hasn't been generated,
    /// and sea fields stay land airfields.
    /// </summary>
    internal class CarrierModels : PackModels
    {
        /// <summary>Screen height share below which a deck prop (the tug, the crew) is culled.</summary>
        const float PropCullHeight = 0.004f;

        CarrierModels(GameObject source) : base(source) { }

        public static CarrierModels Load()
        {
            var source = LoadSource("Carrier");
            return source == null ? null : new CarrierModels(source);
        }

        /// <summary>A small deck prop with no collider, culled once it's a speck.</summary>
        public GameObject Prop(string name, Transform parent, Vector3 localPosition, float yaw)
        {
            var go = Child(name, parent, localPosition, yaw);
            go.AddComponent<LODGroup>().SetLODs(new[] { new LOD(PropCullHeight, new[] { go.GetComponent<Renderer>() }) });
            return go;
        }
    }
}
