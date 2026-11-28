using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using WingingIt.World;
using B = WingingIt.Editor.FlightTestSceneBuilder;

namespace WingingIt.Editor
{
    /// <summary>
    /// Writes <c>Prefabs/Carrier.prefab</c>: the aircraft carrier a field out at sea is built as (<see cref="Maps.AirfieldAnchor.carrier"/>),
    /// from the carrier pack and the airfield pack's AA gun. Laid out like the land airfield, so everything that works a
    /// field works a carrier: the origin in the middle of the runway on the deck (<see cref="DeckHeight"/> above the
    /// sea), landing and take-off toward the bow (+z), a <see cref="RepairZone"/> on the far half, the island off to +x
    /// as the "Control Tower" (Domination's bombable tower), four "AA Gun n" on sponsons at the deck's corners (gun 1
    /// and 4 on one diagonal, the two a capture field keeps), the runway spawn at the stern and the planes waiting down
    /// the port side. The menu's hangar spot is the starboard deck-edge lift. Null when either pack is missing.
    /// </summary>
    internal static class CarrierBuilder
    {
        internal const string PrefabPath = B.Root + "/Prefabs/Carrier.prefab";
        /// <summary>The flight deck's height above the sea (the carrier pack's DECK_HEIGHT).</summary>
        public const float DeckHeight = 16f;
        /// <summary>The runway painted down the deck: as wide as a land runway, two thirds as long.</summary>
        internal static readonly Vector2 RunwaySize = new(40f, 400f);
        /// <summary>
        /// Half the room the hull and its sponsons take on the water, across and along (carrier-local, about its
        /// origin): the sea under all of it has to be open water.
        /// </summary>
        public static readonly Vector2 FootprintHalfSize = new(60f, 240f);
        /// <summary>Where the footprint's middle is off the carrier's origin (the hull runs further toward the bow).</summary>
        public static readonly Vector2 FootprintCenter = new(-4f, 8f);

        const float Surface = 0.1f;
        // Main deck slab (the bow beyond it is in the hull collider): x and z extents, carrier-local.
        static readonly Vector2 DeckX = new(-48f, 40f), DeckZ = new(-215f, 130f);
        static readonly Vector3 IslandOffset = new(35f, 0f, 20f);
        static readonly Vector3 HangarSpot = new(47f, Surface, -65f);
        static readonly Vector3 AirSpawnLocal = new(0f, 300f, -250f);
        const float ZoneCenter = 95f;
        static readonly Vector2 ZoneSize = new(30f, 160f);

        [MenuItem("Winging It/Map/Build Carrier Prefab")]
        static void BuildFromMenu() => Selection.activeObject = Build();

        public static GameObject Build()
        {
            var models = CarrierModels.Load();
            var field = AirfieldModels.Load();
            if (models == null || field == null)
                return null;
            var m = new B.Materials();
            var aaStats = B.WeaponAsset<AAStats>("AAGuns");

            var root = new GameObject("Carrier");
            float halfLength = RunwaySize.y * 0.5f;
            var moving = new List<Transform>(); // the gun heads and the radar turn: not static

            // The deck: a plain box so its top is exactly the surface, like the land runway's slab; the hull, the bow and
            // the lift collide as one mesh.
            var deck = models.Child("CarrierDeck", root.transform, Vector3.zero, castShadows: false);
            var slab = deck.AddComponent<BoxCollider>();
            slab.center = new Vector3((DeckX.x + DeckX.y) * 0.5f, (Surface - 1.6f) * 0.5f, (DeckZ.x + DeckZ.y) * 0.5f);
            slab.size = new Vector3(DeckX.y - DeckX.x, Surface + 1.6f, DeckZ.y - DeckZ.x);
            models.Child("CarrierElevator", root.transform, Vector3.zero, castShadows: false);
            models.Child("CarrierHull", root.transform, Vector3.zero, colliderMesh: "CarrierHullCol");
            models.Child("CarrierFoam", root.transform, Vector3.zero, castShadows: false);

            var zone = new GameObject("Repair Zone").AddComponent<RepairZone>();
            zone.transform.SetParent(root.transform, false);
            zone.transform.localPosition = new Vector3(0f, Surface, ZoneCenter);
            zone.Configure(ZoneSize, 8f);
            models.Child("CarrierRepairPad", zone.transform, Vector3.zero, castShadows: false);

            var buildings = new GameObject("Buildings").transform;
            buildings.SetParent(root.transform, false);
            var island = models.Child("CarrierIsland", buildings, IslandOffset, colliderMesh: "CarrierIslandCol");
            island.name = "Control Tower"; // what the capture fields' defenses look for
            var radar = models.Mounted("CarrierRadar", island.transform, "CarrierIsland");
            radar.AddComponent<Spinner>().Configure(-40f);
            moving.Add(radar.transform);
            models.Prop("DeckTractor", buildings, new Vector3(28f, Surface, -34f), 200f);
            models.Prop("DeckCrewYellow", buildings, new Vector3(26f, Surface, -12f), -90f);
            models.Prop("DeckCrewRed", buildings, new Vector3(-30f, Surface, -190f), 0f);
            var spot = new GameObject("Hangar Spot").transform;
            spot.SetParent(buildings, false);
            spot.localPosition = HangarSpot;
            spot.localRotation = Quaternion.LookRotation(Vector3.left); // nose in over the deck, the sea behind

            var air = new GameObject("Air Spawn").transform;
            air.SetParent(root.transform, false);
            air.localPosition = AirSpawnLocal;
            var ground = new GameObject("Runway Spawn").transform;
            ground.SetParent(root.transform, false);
            ground.localPosition = new Vector3(0f, Surface + 3f, -halfLength + 30f);

            // AA on sponsons off the deck's corners, numbered as the land field's (1 and 4 on one diagonal).
            var aa = new GameObject("AA Guns").transform;
            aa.SetParent(root.transform, false);
            int n = 1;
            foreach (float z in new[] { -halfLength + 30f, halfLength - 90f })
                foreach (var (x, side) in new[] { (-53f, "Port"), (45f, "Starboard") })
                    moving.Add(B.AAGunTurret(aa, $"AA Gun {n++}", new Vector3(x, -1.2f, z), aaStats, m, field, models, "CarrierAABase" + side));

            var airfield = root.AddComponent<Airfield>();
            airfield.Configure("Carrier", 0, true, RunwaySize, air, ground, zone);
            airfield.SetHangarSpot(spot);
            root.AddComponent<AirfieldColors>().Configure(new ClassModels.PlaneMaterials().Team);

            foreach (var t in root.GetComponentsInChildren<Transform>())
                t.gameObject.isStatic = true;
            foreach (var piece in moving)
                foreach (var t in piece.GetComponentsInChildren<Transform>())
                    t.gameObject.isStatic = false;

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }
    }
}
