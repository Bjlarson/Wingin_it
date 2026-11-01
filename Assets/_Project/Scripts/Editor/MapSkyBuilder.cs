using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using WingingIt.Maps;
using WingingIt.World;
using B = WingingIt.Editor.FlightTestSceneBuilder;

namespace WingingIt.Editor
{
    /// <summary>
    /// The sky for any map, from its <see cref="MapSky"/>: sun, fog and skybox on the open scene, and the puffy cloud
    /// banks, raised clear of whatever stands under them (<see cref="HighestPointNear"/>).
    /// </summary>
    internal static class MapSkyBuilder
    {
        const string SkyPath = B.MaterialsFolder + "/Greybox_Sky.mat";

        /// <summary>Sun, fog and skybox of the open scene.</summary>
        public static void ApplyAtmosphere(MapSky sky)
        {
            B.SetUpAtmosphere(sky.fogStart, sky.fogEnd);
            var sun = RenderSettings.sun;
            sun.transform.rotation = Quaternion.Euler(sky.sunAngles.x, sky.sunAngles.y, 0f);
            sun.intensity = sky.sunIntensity;
            sun.color = sky.sunColor;
            RenderSettings.fogColor = sky.fogColor;
            RenderSettings.skybox = sky.skybox != null ? sky.skybox : GreyboxSky();
        }

        /// <summary>The procedural sky with its lower half the fog color, so the sea fades into it with no seam at the horizon.</summary>
        internal static Material GreyboxSky()
        {
            var sky = AssetDatabase.LoadAssetAtPath<Material>(SkyPath);
            if (sky != null)
                return sky;
            sky = new Material(Shader.Find("Skybox/Procedural"));
            sky.SetColor("_GroundColor", RenderSettings.fogColor);
            sky.SetFloat("_AtmosphereThickness", 0.9f);
            AssetDatabase.CreateAsset(sky, SkyPath);
            return sky;
        }

        /// <summary>
        /// A clear day on the heightmap maps (<c>Winging It/Sky</c>): blue overhead, fading to exactly the fog colour at
        /// the horizon and below, so the outskirts and the sea far out dissolve into haze instead of meeting the sky at a
        /// line. Made or updated in place.
        /// </summary>
        internal static Material DaySky(Color fog) =>
            GradientSky("Sky_Day", new Color(0.36f, 0.56f, 0.86f), fog, new Color(1f, 0.96f, 0.85f), haze: 0.5f, sunGlow: 0.4f);

        /// <summary>
        /// A pale, hazy winter sky: overcast grey-blue overhead, a small dim sun and the snow fog's colour from well above
        /// the horizon down, so the far peaks melt into it. Made or updated in place.
        /// </summary>
        internal static Material WinterSky(Color fog) =>
            GradientSky("Sky_Winter", new Color(0.6f, 0.66f, 0.75f), fog, new Color(1f, 0.98f, 0.93f), haze: 0.7f, sunGlow: 0.25f);

        static Material GradientSky(string name, Color zenith, Color fog, Color sun, float haze, float sunGlow)
        {
            string path = $"{B.MaterialsFolder}/{name}.mat";
            var shader = Shader.Find("Winging It/Sky");
            var sky = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (sky == null)
            {
                sky = new Material(shader);
                AssetDatabase.CreateAsset(sky, path);
            }
            sky.shader = shader;
            sky.SetColor("_ZenithColor", zenith);
            sky.SetColor("_HorizonColor", fog);
            sky.SetColor("_SunColor", sun);
            sky.SetFloat("_HazeHeight", haze);
            sky.SetFloat("_HazeCurve", 1.5f);
            sky.SetFloat("_SunSize", 0.0005f);
            sky.SetFloat("_SunGlow", sunGlow);
            EditorUtility.SetDirty(sky);
            return sky;
        }

        /// <summary>Unlit, opaque white for <see cref="Snowfall"/>'s flakes. Made or updated in place.</summary>
        internal static Material SnowflakeMaterial()
        {
            string path = B.MaterialsFolder + "/Env_Snowflake.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Surface", 1f); // transparent, so the flakes can fade in and out
            mat.SetFloat("_Blend", 0f);   // alpha
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Falling snow round the camera, under <paramref name="parent"/>.</summary>
        public static Snowfall BuildSnowfall(Transform parent)
        {
            var snow = new GameObject("Snowfall").AddComponent<Snowfall>();
            snow.transform.SetParent(parent, false);
            snow.Configure(SnowflakeMaterial());
            return snow;
        }

        /// <summary>
        /// Puffy cloud banks (<see cref="CloudBank"/>): an ellipsoid core with puffs around and on top of it, rendered as
        /// collider-less white puffs that match the cover volume. With <see cref="MapSky.mirrorClouds"/>, each bank and
        /// its mirror share one altitude (the higher of the two needed to clear the ground), so both teams' clouds are the
        /// same. With <see cref="MapSky.cloudDrift"/> and a <see cref="FlightBoundary"/> in the scene, each bank drifts
        /// (<see cref="Drift"/>); a mirror drifts down the mirrored lane. Needs the ground's colliders in the scene: the
        /// clearance is found by raycasting down.
        /// </summary>
        public static Transform BuildClouds(Transform parent, MapSky sky, NatureModels nature)
        {
            var group = new GameObject("Clouds").transform;
            group.SetParent(parent, false);
            var mat = B.Materials.Mat("Greybox_Cloud", new Color(0.97f, 0.98f, 1f), smoothness: 0f);
            var boundary = sky.cloudDrift ? Object.FindFirstObjectByType<FlightBoundary>() : null;
            // Drifting, a bank is over the map only part of the time, so each lane carries several, spread round the loop.
            int copies = boundary != null ? Mathf.Max(1, sky.cloudsPerLane) : 1;
            int n = 0, lane = 0, count = System.Linq.Enumerable.Count(sky.AllClouds()) * copies;
            foreach (var bank in sky.clouds)
            {
                var puffs = CloudPuffs(bank.radius, bank.seed, sky.cloudCoreHalfHeight);
                float underside = 0f;
                foreach (var p in puffs)
                    underside = Mathf.Max(underside, p.radii.y - p.center.y);
                float y = bank.altitude;
                foreach (var at in sky.mirrorClouds ? new[] { bank.xz, -bank.xz } : new[] { bank.xz })
                    y = Mathf.Max(y, HighestPointNear(at, bank.radius) + sky.cloudClearance + underside);

                var mirrored = new CloudPuff[puffs.Length];
                for (int i = 0; i < puffs.Length; i++)
                    mirrored[i] = new CloudPuff(new Vector3(-puffs[i].center.x, puffs[i].center.y, -puffs[i].center.z), puffs[i].radii);
                int index = sky.mirrorClouds ? 2 * lane++ : lane++;
                var drift = boundary != null ? Drift(sky, boundary, bank, y, index, count, puffs) : default;
                var twin = boundary != null && sky.mirrorClouds ? Mirror(drift, sky, mirrored) : default;
                for (int c = 0; c < copies; c++)
                {
                    // Copy c is c / copies of the loop further on: the index it would have had, as Drift spaces them.
                    var shifted = Shift(drift, c * 2f * drift.reach / copies);
                    BuildCloudBank(group, $"Cloud {++n}", new Vector3(bank.xz.x, y, bank.xz.y), puffs, shifted, mat, nature);
                    if (sky.mirrorClouds)
                        BuildCloudBank(group, $"Cloud {++n}", new Vector3(-bank.xz.x, y, -bank.xz.y), mirrored, Mirror(shifted, twin),
                            mat, nature);
                }
            }
            return group;
        }

        /// <summary><paramref name="drift"/> starting <paramref name="by"/> m further round its loop.</summary>
        static CloudDrift Shift(CloudDrift drift, float by)
        {
            if (drift.enabled)
                drift.start = Mathf.Repeat(drift.start + drift.reach + by, 2f * drift.reach) - drift.reach;
            return drift;
        }

        /// <summary>The mirror's drift (<paramref name="twin"/>, its lift already made) with the mirror of <paramref name="drift"/>'s start.</summary>
        static CloudDrift Mirror(CloudDrift drift, CloudDrift twin)
        {
            twin.start = -drift.start;
            return twin;
        }

        /// <summary>A drifting bank's bob (m up and down) and how much its puffs breathe (share of their radii).</summary>
        const float DriftBob = 10f, DriftBreathe = 0.05f;
        /// <summary>Metres between the samples of a bank's lift profile, and the steepest it climbs (m up per m along).</summary>
        const float LiftStep = 50f, LiftSlope = 0.25f;

        /// <summary>
        /// How a bank drifts: down the match <see cref="Wind"/> along the lane through its anchor, from the boundary's
        /// middle out to <see cref="MapSky.cloudReach"/> past its edge, all at one speed; with a slow sway across the lane
        /// (so neighbours bunch up and drift apart over a few minutes), a bob and breathing puffs; lifted over high ground
        /// along the way (<see cref="Lift"/>). Bank <paramref name="index"/> of <paramref name="count"/> starts that share
        /// of the way round the loop: spread evenly, so there are always about as many over the map (a mirror starts at
        /// minus its bank's start, which keeps the spread even: see <see cref="Mirror"/>).
        /// </summary>
        static CloudDrift Drift(MapSky sky, FlightBoundary boundary, CloudBankAnchor bank, float altitude, int index, int count,
            CloudPuff[] puffs)
        {
            var rng = new System.Random(bank.seed * 7919 + 1);
            float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var wind = new Vector2(Wind.Direction.x, Wind.Direction.z);
            var middle = new Vector2(boundary.Center.x, boundary.Center.z);
            var drift = new CloudDrift
            {
                enabled = true, middle = middle, wind = wind, reach = boundary.radius + sky.cloudReach, fade = sky.cloudFade,
                speed = sky.cloudSpeed,
                sway = Range(100f, 200f), swayPeriod = Range(240f, 420f), swayPhase = Range(0f, Mathf.PI * 2f),
                bob = DriftBob, bobPeriod = Range(60f, 100f), bobPhase = Range(0f, Mathf.PI * 2f),
                breathe = DriftBreathe, seed = bank.seed, altitude = altitude, liftStep = LiftStep,
            };
            // With mirrors, bank k (index 2k) starts at (2k + 0.5) steps of 2 reach / count, its mirror at minus that,
            // which is (count - 2k - 0.5) steps: the odd half-steps between. Without, each bank takes the next step.
            float step = 2f * drift.reach / count;
            drift.start = -drift.reach + step * (index + 0.5f);
            drift.lane = Vector2.Dot(bank.xz - middle, drift.Across);
            drift.lift = Lift(drift, sky, puffs);
            return drift;
        }

        /// <summary>The drift of a bank's mirror through the middle: the mirrored lane and sway, from the mirrored start.</summary>
        static CloudDrift Mirror(CloudDrift drift, MapSky sky, CloudPuff[] puffs)
        {
            drift.start = -drift.start;
            drift.lane = -drift.lane;
            drift.swayPhase += Mathf.PI;
            drift.lift = Lift(drift, sky, puffs);
            return drift;
        }

        /// <summary>
        /// The lowest the bank's centre may be at each <see cref="LiftStep"/> down its path: its underside (breathing and
        /// bobbing at their most) <see cref="MapSky.cloudClearance"/> above the highest ground anywhere it can reach
        /// there, swaying included. Then smoothed so it never climbs steeper than <see cref="LiftSlope"/>: it starts
        /// rising early rather than leaping a ridge.
        /// </summary>
        static float[] Lift(CloudDrift drift, MapSky sky, CloudPuff[] puffs)
        {
            float underside = 0f, extent = 0f;
            foreach (var p in puffs)
            {
                underside = Mathf.Max(underside, p.radii.y * (1f + drift.breathe) - p.center.y);
                extent = Mathf.Max(extent,
                    new Vector2(p.center.x, p.center.z).magnitude + Mathf.Max(p.radii.x, p.radii.z) * (1f + drift.breathe));
            }
            int count = Mathf.Max(2, Mathf.CeilToInt(2f * drift.reach / LiftStep) + 1);
            var lift = new float[count];
            for (int i = 0; i < count; i++)
            {
                Vector2 xz = drift.middle + drift.wind * (-drift.reach + i * LiftStep) + drift.Across * drift.lane;
                lift[i] = HighestPointWithin(xz, extent + drift.sway, 50f) + sky.cloudClearance + underside + drift.bob;
            }
            float fall = LiftSlope * LiftStep;
            for (int i = 1; i < count; i++)
                lift[i] = Mathf.Max(lift[i], lift[i - 1] - fall);
            for (int i = count - 2; i >= 0; i--)
                lift[i] = Mathf.Max(lift[i], lift[i + 1] - fall);
            return lift;
        }

        /// <summary>The highest solid surface on a grid every <paramref name="spacing"/> m within <paramref name="radius"/> of <paramref name="xz"/>.</summary>
        static float HighestPointWithin(Vector2 xz, float radius, float spacing)
        {
            float best = 0f;
            for (float dz = -radius; dz <= radius; dz += spacing)
            for (float dx = -radius; dx <= radius; dx += spacing)
            {
                if (dx * dx + dz * dz > radius * radius)
                    continue;
                var from = new Vector3(xz.x + dx, 2000f, xz.y + dz);
                if (Physics.Raycast(from, Vector3.down, out var hit, 3000f, ~0, QueryTriggerInteraction.Ignore))
                    best = Mathf.Max(best, hit.point.y);
            }
            return best;
        }

        /// <summary>One bank's puffs, relative to its center: a big flat core, a ring of side puffs, and two on top.</summary>
        static CloudPuff[] CloudPuffs(float radius, int seed, float h)
        {
            var rng = new System.Random(seed);
            float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var puffs = new List<CloudPuff> { new(Vector3.zero, new Vector3(radius * 0.6f, h, radius * 0.6f)) };
            int ring = 6 + rng.Next(3);
            float start = Range(0f, Mathf.PI * 2f);
            for (int i = 0; i < ring; i++)
            {
                float a = start + i * Mathf.PI * 2f / ring + Range(-0.25f, 0.25f);
                float d = radius * Range(0.45f, 0.65f);
                float r = radius * Range(0.3f, 0.42f);
                puffs.Add(new CloudPuff(new Vector3(Mathf.Cos(a) * d, h * Range(-0.25f, 0.15f), Mathf.Sin(a) * d),
                    new Vector3(r, h * Range(0.6f, 0.85f), r * Range(0.85f, 1.15f))));
            }
            for (int i = 0; i < 2; i++)
            {
                float a = Range(0f, Mathf.PI * 2f);
                float d = radius * Range(0.1f, 0.3f);
                float r = radius * Range(0.3f, 0.4f);
                puffs.Add(new CloudPuff(new Vector3(Mathf.Cos(a) * d, h * Range(0.45f, 0.65f), Mathf.Sin(a) * d),
                    new Vector3(r, h * Range(0.55f, 0.7f), r)));
            }
            return puffs.ToArray();
        }

        /// <summary>
        /// One bank: a faceted puff mesh per cover puff (the nature pack's unit-radius CloudPuffA-C, scaled to its radii),
        /// or a greybox sphere when the pack hasn't been generated.
        /// </summary>
        static void BuildCloudBank(Transform parent, string name, Vector3 position, CloudPuff[] puffs, CloudDrift drift,
            Material mat, NatureModels nature)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            if (drift.enabled)
                position = CloudMotion.Origin(drift, 0d); // where it is at time 0, so the scene shows it as play starts
            root.position = position;
            for (int i = 0; i < puffs.Length; i++)
            {
                Renderer r;
                if (nature != null)
                {
                    var go = nature.Place($"CloudPuff{"ABC"[i % 3]}", root, position + puffs[i].center, collider: false, castShadows: false);
                    go.name = $"Puff {i + 1}";
                    go.transform.localScale = puffs[i].radii;
                    r = go.GetComponent<Renderer>();
                    r.sharedMaterial = nature.CloudMaterial; // unlit: the baked tones are the shading, so no grey undersides
                }
                else
                {
                    r = B.Sphere($"Puff {i + 1}", root, puffs[i].center, 1f, mat, false);
                    r.transform.localScale = puffs[i].radii * 2f;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                r.receiveShadows = false;
            }
            root.gameObject.AddComponent<CloudBank>().Configure(puffs, drift, nature != null ? 1f : 2f);
            foreach (var t in root.GetComponentsInChildren<Transform>())
                t.gameObject.isStatic = !drift.enabled; // a drifting bank moves its puffs: static batching would freeze them
        }

        /// <summary>The highest solid surface (ground, sea, building) at <paramref name="xz"/> or within <paramref name="radius"/> of it.</summary>
        internal static float HighestPointNear(Vector2 xz, float radius)
        {
            float best = 0f;
            for (int ring = 0; ring <= 2; ring++)
            {
                float r = radius * ring / 2f;
                int samples = ring == 0 ? 1 : 12;
                for (int k = 0; k < samples; k++)
                {
                    float a = k * Mathf.PI * 2f / samples;
                    var from = new Vector3(xz.x + Mathf.Cos(a) * r, 2000f, xz.y + Mathf.Sin(a) * r);
                    if (Physics.Raycast(from, Vector3.down, out var hit, 3000f, ~0, QueryTriggerInteraction.Ignore))
                        best = Mathf.Max(best, hit.point.y);
                }
            }
            return best;
        }
    }
}
