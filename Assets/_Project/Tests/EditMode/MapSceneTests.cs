using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using WingingIt.Bots;
using WingingIt.Maps;
using WingingIt.Match;
using WingingIt.World;

namespace WingingIt.Tests
{
    /// <summary>
    /// Each game map is its own scene (<c>Scenes/Maps/Map_&lt;name&gt;</c>) with only what every mode needs, built by
    /// <c>Winging It/Map/Build All Map Scenes</c>. Opens each one beside the open scene and closes it again.
    /// </summary>
    public class MapSceneTests
    {
        /// <summary>The shipped maps, in map select order.</summary>
        static readonly string[] GameMaps = { "IslandV2", "BroadReach", "ShatteredArchipelago", "MountainRange" };
        /// <summary>Every map scene: the shipped ones and the tests' Island.</summary>
        static readonly string[] Maps = { "IslandV2", "BroadReach", "ShatteredArchipelago", "MountainRange", "Island" };

        static string Path(string map) => $"Assets/_Project/Scenes/Maps/Map_{map}.unity";

        static T[] InScene<T>(Scene scene) where T : Component
        {
            var found = new System.Collections.Generic.List<T>();
            foreach (var root in scene.GetRootGameObjects())
                found.AddRange(root.GetComponentsInChildren<T>(true));
            return found.ToArray();
        }

        static void WithScene(string map, System.Action<Scene> check)
        {
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(Path(map)), $"{Path(map)} is not built");
            var scene = EditorSceneManager.OpenScene(Path(map), OpenSceneMode.Additive);
            try { check(scene); }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        [TestCaseSource(nameof(Maps))]
        public void HoldsTheSharedWorld(string map)
        {
            WithScene(map, scene =>
            {
                var marker = InScene<MapScene>(scene);
                Assert.AreEqual(1, marker.Length, "one MapScene marker");
                Assert.IsNotNull(marker[0].Definition, "the marker names its definition");
                Assert.AreEqual(map, marker[0].Definition.name);
                Assert.GreaterOrEqual(InScene<Terrain>(scene).Length, 1, "terrain");
                Assert.AreEqual(1, InScene<OceanSurface>(scene).Length, "sea");
                Assert.AreEqual(1, InScene<FlightBoundary>(scene).Length, "flight boundary");
                Assert.AreEqual(1, InScene<Light>(scene).Length, "one sun");
            });
        }

        [TestCaseSource(nameof(Maps))]
        public void HasNoModePieces(string map)
        {
            WithScene(map, scene =>
            {
                Assert.IsEmpty(InScene<Airfield>(scene), "airfields come from the layout");
                Assert.IsEmpty(InScene<ApproachLane>(scene), "lanes come with the airfields");
                Assert.IsEmpty(InScene<FieldDefenses>(scene), "AA comes from the layout");
                Assert.IsEmpty(InScene<BannerStand>(scene), "banner stands come from the layout");
                Assert.IsEmpty(InScene<ModeArena>(scene), "arenas come from the layout");
                Assert.IsEmpty(InScene<MatchManager>(scene), "the match is not part of a map");
                Assert.IsEmpty(InScene<BotRoster>(scene), "bots are not part of a map");
                Assert.IsEmpty(InScene<LevelSettings>(scene), "spawn settings are not part of a map");
                Assert.IsEmpty(InScene<Camera>(scene), "the camera comes with the player or the menu");
            });
        }

        static readonly string[] NewMaps = { "IslandV2", "BroadReach", "ShatteredArchipelago", "MountainRange" };

        [TestCaseSource(nameof(NewMaps))]
        public void NewMapHasFlatPadsAndLandmarks(string mapName)
        {
            WithScene(mapName, scene =>
            {
                var terrain = InScene<Terrain>(scene)[0];
                var map = InScene<MapScene>(scene)[0].Definition;
                foreach (var field in map.layout.airfields)
                {
                    if (field.carrier)
                        continue; // afloat: no pad (SeaFields_AreCarriers_OnOpenWater)
                    // The runway and its apron (the pad less a margin) stand on ground level with the runway.
                    var rotation = Quaternion.Euler(0f, field.yaw, 0f);
                    for (float v = -350f; v <= 350f; v += 50f)
                    for (float u = -100f; u <= 100f; u += 50f)
                    {
                        Vector3 p = new Vector3(field.position.x, 0f, field.position.y) + rotation * new Vector3(u, 0f, v);
                        float ground = terrain.SampleHeight(p) + terrain.transform.position.y;
                        Assert.AreEqual(field.elevation, ground, 0.6f, $"{field.name} pad at ({p.x:F0}, {p.z:F0})");
                    }
                }
                Assert.AreEqual(map.landmarks.Count, InScene<Landmark>(scene).Length, "the definition's landmarks");
                Assert.Greater(map.sky.clouds.Count, 0, "cloud banks");
            });
        }

        /// <summary>
        /// The sea maps' homes, which stood on strips built out of open water, are carriers instead: no sand pad under
        /// them, the heightmap's own sea bed, deep everywhere under the hull (the carrier pack's ~470 x 90 m), the deck
        /// 16 m up. (The capture fields stay shore strips: no open water on the line between the homes takes a carrier.)
        /// </summary>
        [TestCase("IslandV2", 2)]
        [TestCase("ShatteredArchipelago", 2)]
        public void SeaFields_AreCarriers_OnOpenWater(string mapName, int carriers)
        {
            WithScene(mapName, scene =>
            {
                var terrain = InScene<Terrain>(scene)[0];
                var map = InScene<MapScene>(scene)[0].Definition;
                var afloat = map.layout.airfields.FindAll(a => a.carrier);
                Assert.AreEqual(carriers, afloat.Count, string.Join(", ", afloat.ConvertAll(a => a.name)));
                Assert.IsTrue(map.layout.airfields.FindAll(a => a.home).TrueForAll(a => a.carrier), "the homes are carriers");
                foreach (var field in afloat)
                {
                    Assert.AreEqual(map.seaLevel + 16f, field.elevation, 0.01f, $"{field.name}'s deck height");
                    var rotation = Quaternion.Euler(0f, field.yaw, 0f);
                    for (float v = -230f; v <= 240f; v += 20f)
                    for (float u = -60f; u <= 50f; u += 10f)
                    {
                        Vector3 p = new Vector3(field.position.x, 0f, field.position.y) + rotation * new Vector3(u, 0f, v);
                        float ground = terrain.SampleHeight(p) + terrain.transform.position.y;
                        Assert.Less(ground, map.seaLevel - 2f, $"{field.name}: sea bed at ({p.x:F0}, {p.z:F0})");
                    }
                }
            });
        }

        [TestCase("IslandV2", "Tropics", "StiltHut")]
        [TestCase("BroadReach", "Prairie", "Barn")]
        [TestCase("ShatteredArchipelago", "Isles", "SeaArch")]
        [TestCase("MountainRange", "Alpine", "CableStation")]
        public void EachMapHasItsOwnPack_OffThePads(string mapName, string pack, string signature)
        {
            WithScene(mapName, scene =>
            {
                var map = InScene<MapScene>(scene)[0].Definition;
                Transform group = null;
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == "World")
                        group = root.transform.Find(pack);
                Assert.IsNotNull(group, $"the {pack} pack under World");
                var pieces = group.GetComponentsInChildren<MeshRenderer>();
                Assert.Greater(pieces.Length, 30, $"{pack} pieces");
                Assert.IsTrue(System.Array.Exists(pieces, r => r.name == signature), $"a {signature}");
                // Nothing of the pack stands on a runway pad (the pad's flat part, in the field's frame).
                foreach (var r in pieces)
                foreach (var field in map.layout.airfields)
                {
                    var local = Quaternion.Euler(0f, -field.yaw, 0f) *
                        new Vector3(r.transform.position.x - field.position.x, 0f, r.transform.position.z - field.position.y);
                    Assert.IsFalse(Mathf.Abs(local.x) < 130f && Mathf.Abs(local.z) < 400f, $"{r.name} on {field.name}'s pad");
                }
                // Its trees and small props are drawn by the terrain, as pack prototypes.
                var terrain = InScene<Terrain>(scene)[0].terrainData;
                Assert.IsTrue(System.Array.Exists(terrain.treePrototypes,
                    p => AssetDatabase.GetAssetPath(p.prefab).Contains($"/Prefabs/MapPacks/{pack}/")), $"{pack} terrain props");
            });
        }

        /// <summary>
        /// Yachts cruise and a village boat or two work the water (living-world.md, section 4): every route is closed,
        /// afloat in water deep enough for its hull, clear of every field (carriers too), and the boats aren't static.
        /// </summary>
        [TestCase("IslandV2", 6)]
        [TestCase("ShatteredArchipelago", 4)]
        public void BoatsSail_InDeepWater_OffTheFields(string mapName, int atLeast)
        {
            WithScene(mapName, scene =>
            {
                var terrain = InScene<Terrain>(scene)[0];
                var map = InScene<MapScene>(scene)[0].Definition;
                var boats = InScene<BoatRoute>(scene);
                Assert.GreaterOrEqual(boats.Length, atLeast, "boats under way");
                Assert.IsTrue(System.Array.Exists(boats, b => b.name == "Sailboat"), "a yacht cruising");
                Assert.IsNotEmpty(InScene<Bobber>(scene), "moored boats still bob at the jetties");
                foreach (var boat in boats)
                {
                    Assert.IsFalse(boat.gameObject.isStatic, $"{boat.name} is static");
                    Assert.GreaterOrEqual(boat.Route.Length, 24, $"{boat.name}'s route");
                    Assert.Greater(boat.Speed, 0f);
                    float draft = boat.name == "Sailboat" ? 6f : 1.5f;
                    foreach (var p in boat.Route)
                    {
                        Assert.AreEqual(map.seaLevel, p.y, 1e-3f, $"{boat.name}'s route at sea level");
                        float ground = terrain.SampleHeight(p) + terrain.transform.position.y;
                        Assert.Less(ground, map.seaLevel - draft + 0.5f, $"{boat.name} aground at ({p.x:F0}, {p.z:F0})");
                        foreach (var field in map.layout.airfields)
                        {
                            var local = Quaternion.Euler(0f, -field.yaw, 0f) *
                                new Vector3(p.x - field.position.x, 0f, p.z - field.position.y);
                            Assert.IsFalse(Mathf.Abs(local.x) < 130f && Mathf.Abs(local.z) < 400f,
                                $"{boat.name} sails through {field.name}");
                        }
                    }
                }
            });
        }

        /// <summary>
        /// living-world.md, section 3: every bank drifts (so none is static-batched in place), and stepped round a whole
        /// loop of the sky, every puff over the map floats 60 m or more clear of what's under it, there are always plenty
        /// of full-size banks over the map, and each bank of a mirrored sky has a twin down the mirrored lane.
        /// </summary>
        [TestCaseSource(nameof(Maps))]
        public void Clouds_DriftOverTheMap_ClearOfTheGround(string mapName)
        {
            WithScene(mapName, scene =>
            {
                var boundary = InScene<FlightBoundary>(scene)[0];
                var banks = InScene<CloudBank>(scene);
                var sky = mapName == "Island" ? null : InScene<MapScene>(scene)[0].Definition.sky;
                Physics.SyncTransforms();
                foreach (var bank in banks)
                {
                    Assert.IsTrue(bank.Drifts, $"{bank.name} doesn't drift");
                    foreach (var t in bank.GetComponentsInChildren<Transform>())
                        Assert.IsFalse(t.gameObject.isStatic, $"{t.name} of {bank.name} is static");
                    Assert.AreEqual(bank.RestPuffs.Count, bank.transform.childCount, $"{bank.name}: a part per puff");
                }
                if (sky == null || sky.mirrorClouds)
                    foreach (var bank in banks)
                        Assert.IsTrue(System.Array.Exists(banks, b => Mathf.Abs(b.Drift.lane + bank.Drift.lane) < 0.01f &&
                            Mathf.Abs(b.Drift.start + bank.Drift.start) < 0.01f && b.RestPuffs.Count == bank.RestPuffs.Count),
                            $"{bank.name} has no mirror for the other team");

                var d0 = banks[0].Drift;
                double loop = 2d * d0.reach / d0.speed;
                var puffs = new CloudPuff[64];
                for (double time = 0d; time <= loop; time += 10d)
                {
                    int full = 0;
                    foreach (var bank in banks)
                    {
                        Vector3 origin = bank.PoseAt(time, null, puffs);
                        if (boundary.HorizontalDistance(origin) > boundary.radius)
                            continue;
                        if (CloudMotion.Life(bank.Drift, origin) > 0.9f)
                            full++;
                        for (int i = 0; i < bank.RestPuffs.Count; i++)
                        {
                            if (puffs[i].radii.x <= 0.01f)
                                continue;
                            Vector3 bottom = origin + puffs[i].center - Vector3.up * puffs[i].radii.y;
                            foreach (var hit in Physics.RaycastAll(bottom, Vector3.down, 3000f, ~0, QueryTriggerInteraction.Ignore))
                                if (hit.collider.gameObject.scene == scene) // not the menu's stage, if it's open
                                    Assert.GreaterOrEqual(hit.distance, 60f,
                                        $"{bank.name} at {time:0} s sits on {hit.collider.name}: no room to fly under it");
                        }
                    }
                    Assert.GreaterOrEqual(full, 6, $"only {full} full banks over the map at {time:0} s");
                }
            });
        }

        [Test]
        public void IslandMapKeepsItsScenery()
        {
            WithScene("Island", scene =>
            {
                var world = System.Array.Find(scene.GetRootGameObjects(), g => g.name == "World");
                Assert.IsNotNull(world);
                Assert.IsNotNull(world.transform.Find("Clouds"), "clouds");
                Assert.Greater(world.transform.childCount, 6, "city, canal, bridges, mesas and landmarks under World");
            });
        }

        [Test]
        public void MapSelect_HasACardPerMap_EachInBuildSettings()
        {
            Assert.AreEqual(GameMaps.Length, MapInfo.All.Count, "a map select card per game map");
            for (int i = 0; i < GameMaps.Length; i++)
            {
                var card = MapInfo.All[i];
                Assert.AreEqual($"Map_{GameMaps[i]}", card.Scene);
                Assert.AreEqual(i, MapInfo.IndexOf(card.Scene));
                Assert.IsFalse(string.IsNullOrEmpty(card.Name) || string.IsNullOrEmpty(card.Pitch), $"{card.Scene}: name and pitch");
                Assert.IsTrue(System.Array.Exists(EditorBuildSettings.scenes, s => s.enabled && s.path == Path(GameMaps[i])),
                    $"{card.Scene} is in Build Settings, so the match can load it");
            }
            Assert.AreEqual(-1, MapInfo.IndexOf("Island"), "only map scenes");
        }

        [Test]
        public void TestIsland_HasNoCard_AndIsLeftOutOfTheRelease()
        {
            Assert.AreEqual(-1, MapInfo.IndexOf("Map_Island"), "no map select card");
            foreach (var path in new[] { Path("Island"), "Assets/_Project/Scenes/Island.unity" })
                Assert.IsFalse(System.Array.Exists(EditorBuildSettings.scenes, s => s.path == path), $"{path} is not in Build Settings");
        }

        [Test]
        public void MountainRange_IsSnowy()
        {
            WithScene("MountainRange", scene =>
            {
                var map = InScene<MapScene>(scene)[0].Definition;
                Assert.IsTrue(map.rules.winter, "winter rules: no grass, snowy woods");
                Assert.AreEqual(1, InScene<Snowfall>(scene).Length, "snow falls");
                var terrain = InScene<Terrain>(scene)[0].terrainData;
                // The snow layer (splat 3) covers most of the ground; grass (splat 0) none of it.
                var splat = terrain.GetAlphamaps(0, 0, terrain.alphamapWidth, terrain.alphamapHeight);
                double grass = 0, snow = 0;
                for (int z = 0; z < splat.GetLength(0); z += 8)
                for (int x = 0; x < splat.GetLength(1); x += 8)
                {
                    grass += splat[z, x, 0];
                    snow += splat[z, x, 3];
                }
                Assert.Greater(snow, 4 * grass + 1, $"snow {snow:F0} vs grass {grass:F0}");
                int snowyPines = 0;
                foreach (var tree in terrain.treeInstances)
                {
                    string kind = terrain.treePrototypes[tree.prototypeIndex].prefab.name;
                    Assert.IsFalse(kind.StartsWith("TreeOak") || kind.StartsWith("TreePalm"), $"a {kind} in the snow");
                    if (kind == "TreePineSnow")
                        snowyPines++;
                }
                Assert.Greater(snowyPines, 1000, "snowy pine woods");
            });
            WithScene("BroadReach", scene => Assert.IsEmpty(InScene<Snowfall>(scene), "only the winter map snows"));
        }

        [TestCase("IslandV2")]
        [TestCase("BroadReach")]
        [TestCase("MountainRange")]
        public void Outskirts_CarryTheGroundOn_IntoAHazeTheSkyMatches(string mapName)
        {
            WithScene(mapName, scene =>
            {
                var map = InScene<MapScene>(scene)[0].Definition;
                var terrains = InScene<Terrain>(scene);
                var main = terrains[0];
                var outskirts = System.Array.Find(terrains, t => t.name == "Outskirts");
                Assert.IsNotNull(outskirts, "an Outskirts terrain");
                Assert.IsNull(outskirts.GetComponent<TerrainCollider>(), "render only: the boundary keeps planes inside");
                var data = outskirts.terrainData;
                Assert.LessOrEqual(data.terrainLayers.Length, 4, "one terrain pass");
                Assert.Greater(data.size.x, map.worldSize + 6000f, "reaches well past the edge");
                int n = data.holesResolution;
                Assert.IsFalse(data.GetHoles(n / 2, n / 2, 1, 1)[0, 0], "the map's own square is cut out");

                // Just past the middle of each edge, the outskirts' ground carries on from the map's.
                float half = map.worldSize * 0.5f;
                foreach (var dir in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                {
                    float inside = main.SampleHeight(dir * (half - 10f)) + main.transform.position.y;
                    float past = outskirts.SampleHeight(dir * (half + 30f)) + outskirts.transform.position.y;
                    Assert.AreEqual(inside, past, 30f, $"{mapName} edge toward {dir}");
                }

                var sky = map.sky.skybox;
                Assert.AreEqual("Winging It/Sky", sky.shader.name);
                Assert.AreEqual(map.sky.fogColor, sky.GetColor("_HorizonColor"), "the horizon is the fog colour, so the far ground melts into it");
            });
        }
    }
}
