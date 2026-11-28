using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using WingingIt.Maps;
using D = WingingIt.Editor.MapDresser;

namespace WingingIt.Editor
{
    /// <summary>
    /// Streams and ribbon lakes on a heightmap map: each one a hand-traced centreline (its <see cref="Spec"/>, in the
    /// map's definition script), smoothed, with its water level found from the ground under it (a stream runs ever
    /// downhill; a lake is flat). <see cref="Carve"/> cuts the bed and banks into the heightmap before the terrain is
    /// built (a few metres at most: the lines follow the valley floors); <see cref="Build"/> lays the water as a ribbon
    /// mesh (open water with ice along the edges for a stream, a solid sheet of ice for a frozen lake), and
    /// <see cref="ClaimBanks"/> keeps the dressing and the trees off it. Planned the same way every time from the
    /// pad-levelled ground, so the terrain, the dressing and the roads' bridges all agree.
    /// </summary>
    internal sealed class MapWaterways
    {
        /// <summary>One stream or lake, as the definition traces it.</summary>
        internal sealed class Spec
        {
            public string Name;
            /// <summary>The centreline, from the source (or a lake's upper end) on downstream.</summary>
            public Vector2[] Path;
            /// <summary>Half the water's width (m) at the start and at the end; it wanders ±<see cref="Wobble"/> of that between.</summary>
            public float HalfWidthFrom, HalfWidthTo, Wobble = 0.25f;
            /// <summary>A lake's flat water level (m); null for a stream, which finds its own way down.</summary>
            public float? Level;
            /// <summary>A stream's lowest level (m): where it runs into a lake, that lake's level.</summary>
            public float MouthLevel = float.NegativeInfinity;
            /// <summary>Frozen over: a sheet of ice to stand on (a collider), rounded ends. Otherwise open water.</summary>
            public bool Frozen;
            /// <summary>How deep (m) the bed is under the water's middle.</summary>
            public float Depth = 1.5f;
        }

        /// <summary>A planned waterway: points every <see cref="Step"/> m, the half width and water level at each.</summary>
        internal sealed class Way
        {
            public Spec Spec;
            public List<Vector2> Line;
            public float[] HalfWidth, Level;
            public Vector2 Min, Max;
        }

        const float Step = 4f;
        /// <summary>The bank (m) past the water's edge, eased from just over the water back into the land.</summary>
        public const float Bank = 9f;

        public readonly List<Way> Ways = new();

        /// <summary>The waterways a map's definition traces, or null for none.</summary>
        static List<Spec> Specs(MapDefinition map) => map.name switch
        {
            "MountainRange" => MountainRangeDefinition.Waterways(),
            _ => null,
        };

        /// <summary>The map's waterways planned on its pad-levelled ground (before any carving), or null when it has none.</summary>
        public static MapWaterways For(MapDefinition map)
        {
            var specs = Specs(map);
            if (specs == null || specs.Count == 0)
                return null;
            return new MapWaterways(map, MapTerrainBuilder.LoadGround(map, carveWater: false), specs);
        }

        /// <summary>Plans <paramref name="specs"/> over <paramref name="ground"/> (already pad-levelled, not yet carved).</summary>
        public static MapWaterways For(MapDefinition map, Heightmap ground)
        {
            var specs = Specs(map);
            return specs == null || specs.Count == 0 ? null : new MapWaterways(map, ground, specs);
        }

        MapWaterways(MapDefinition map, Heightmap ground, List<Spec> specs)
        {
            foreach (var spec in specs)
            {
                var line = MapRoads.Smooth(new List<Vector2>(spec.Path), Step);
                int n = line.Count;
                var way = new Way { Spec = spec, Line = line, HalfWidth = new float[n], Level = new float[n] };
                float length = 0f, total = 0f;
                for (int i = 1; i < n; i++)
                    total += Vector2.Distance(line[i - 1], line[i]);
                float seed = 0f;
                foreach (char ch in spec.Name)
                    seed = (seed * 31f + ch) % 997f;
                seed *= 0.137f;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0)
                        length += Vector2.Distance(line[i - 1], line[i]);
                    float t = length / total;
                    float hw = Mathf.Lerp(spec.HalfWidthFrom, spec.HalfWidthTo, t);
                    hw *= 1f + spec.Wobble * (Mathf.PerlinNoise(length / 70f + seed, seed) * 2f - 1f);
                    // A lake narrows to rounded ends; a stream is born narrow.
                    float end = spec.Frozen ? Mathf.Min(length, total - length) : length;
                    float taper = Mathf.SmoothStep(0f, 1f, end / (spec.HalfWidthFrom * (spec.Frozen ? 4f : 6f)));
                    way.HalfWidth[i] = hw * Mathf.Lerp(spec.Frozen ? 0.55f : 0.6f, 1f, taper);
                }

                if (spec.Level is { } flat)
                    for (int i = 0; i < n; i++)
                        way.Level[i] = flat;
                else
                {
                    // Downhill all the way: a little under the lowest ground met so far, smoothed, never rising.
                    float low = float.PositiveInfinity;
                    for (int i = 0; i < n; i++)
                    {
                        low = Mathf.Min(low, map.GroundHeight(ground, line[i].x, line[i].y) - 1f);
                        way.Level[i] = low;
                    }
                    var smooth = new float[n];
                    for (int i = 0; i < n; i++)
                    {
                        float sum = 0f;
                        int count = 0;
                        for (int k = Mathf.Max(0, i - 6); k <= Mathf.Min(n - 1, i + 6); k++, count++)
                            sum += way.Level[k];
                        smooth[i] = sum / count;
                    }
                    for (int i = 0; i < n; i++)
                        way.Level[i] = Mathf.Max(spec.MouthLevel, i == 0 ? smooth[0] : Mathf.Min(smooth[i], way.Level[i - 1]));
                }

                float reach = 0f;
                foreach (var hw in way.HalfWidth)
                    reach = Mathf.Max(reach, hw);
                reach += Bank + 2f;
                way.Min = new Vector2(float.MaxValue, float.MaxValue);
                way.Max = new Vector2(float.MinValue, float.MinValue);
                foreach (var p in line)
                {
                    way.Min = Vector2.Min(way.Min, p - Vector2.one * reach);
                    way.Max = Vector2.Max(way.Max, p + Vector2.one * reach);
                }
                Ways.Add(way);
            }
        }

        /// <summary>
        /// The nearest point of <paramref name="way"/>'s centreline to <paramref name="p"/>: how far off it is, and the
        /// water level and half width there. Infinite distance outside the way's bounds.
        /// </summary>
        static float Nearest(Way way, Vector2 p, out float level, out float halfWidth)
        {
            level = halfWidth = 0f;
            if (p.x < way.Min.x || p.y < way.Min.y || p.x > way.Max.x || p.y > way.Max.y)
                return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            var line = way.Line;
            for (int i = 0; i < line.Count - 1; i++)
            {
                Vector2 a = line[i], ab = line[i + 1] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                float d = Vector2.Distance(p, a + ab * t);
                if (d < best)
                {
                    best = d;
                    level = Mathf.Lerp(way.Level[i], way.Level[i + 1], t);
                    halfWidth = Mathf.Lerp(way.HalfWidth[i], way.HalfWidth[i + 1], t);
                }
            }
            return best;
        }

        /// <summary>
        /// How far (m) <paramref name="p"/> is outside the water's edge (negative in the water) of the nearest way, and
        /// that way and its water level there; infinity with no way near.
        /// </summary>
        public float OffWater(Vector2 p, out Way nearest, out float level)
        {
            float best = float.PositiveInfinity;
            nearest = null;
            level = 0f;
            foreach (var way in Ways)
            {
                float d = Nearest(way, p, out float l, out float hw) - hw;
                if (d < best)
                {
                    best = d;
                    nearest = way;
                    level = l;
                }
            }
            return best;
        }

        /// <summary>
        /// Cuts each way's bed into <paramref name="heightmap"/> (deepest under the middle) and eases its banks from just
        /// over the water back into the land, raising them where the land beside would let the water out. Where two ways
        /// meet (a stream's mouth in a lake), the deeper cut wins.
        /// </summary>
        public void Carve(MapDefinition map, Heightmap heightmap)
        {
            int res = heightmap.Resolution;
            float cell = map.worldSize / (res - 1);
            Vector2 min = new(float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue);
            foreach (var way in Ways)
            {
                min = Vector2.Min(min, way.Min);
                max = Vector2.Max(max, way.Max);
            }
            int ix0 = Mathf.Max(0, Mathf.FloorToInt(min.x / cell + (res - 1) * 0.5f));
            int ix1 = Mathf.Min(res - 1, Mathf.CeilToInt(max.x / cell + (res - 1) * 0.5f));
            int iz0 = Mathf.Max(0, Mathf.FloorToInt(min.y / cell + (res - 1) * 0.5f));
            int iz1 = Mathf.Min(res - 1, Mathf.CeilToInt(max.y / cell + (res - 1) * 0.5f));
            for (int iz = iz0; iz <= iz1; iz++)
            for (int ix = ix0; ix <= ix1; ix++)
            {
                var p = map.WorldXZ(ix / (float)(res - 1), iz / (float)(res - 1));
                float g = map.WorldHeight(heightmap.Values[iz, ix]);
                float target = float.PositiveInfinity;
                foreach (var way in Ways)
                {
                    float d = Nearest(way, p, out float level, out float hw);
                    if (d >= hw + Bank)
                        continue;
                    if (d < hw)
                    {
                        float u = d / hw;
                        target = Mathf.Min(target, Mathf.Min(g, level - 0.4f - way.Spec.Depth * (1f - u * u)));
                    }
                    else
                    {
                        float s = Mathf.SmoothStep(0f, 1f, (d - hw) / Bank);
                        target = Mathf.Min(target, Mathf.Lerp(level + 0.3f, g, s));
                    }
                }
                if (!float.IsPositiveInfinity(target))
                    heightmap.Values[iz, ix] = map.ToValue(target);
            }
        }

        /// <summary>Claims the water and its banks (no trees, no building), every few metres along each way.</summary>
        public void ClaimBanks(D d)
        {
            foreach (var way in Ways)
                for (int i = 0; i < way.Line.Count; i += 2)
                    d.ClaimBare(way.Line[i], way.HalfWidth[i] + 5f);
        }

        /// <summary>
        /// The water meshes under <paramref name="parent"/>: one for the open streams (no collider: a plane flies into
        /// the bed just under it) and one for the frozen lakes (solid ice, landable), each a ribbon with rounded ends.
        /// </summary>
        public void Build(Transform parent, string meshFolder, string mapName)
        {
            var group = new GameObject("Water").transform;
            group.SetParent(parent, false);
            foreach (bool frozen in new[] { false, true })
            {
                var ways = Ways.FindAll(w => w.Spec.Frozen == frozen);
                if (ways.Count == 0)
                    continue;
                var mesh = Ribbons(ways, frozen ? 0.06f : 0f, frozen ? 1.2f : 0.9f, frozen ? 48f : 0f);
                mesh.name = frozen ? "LakeIce" : "Streams";
                string path = $"{meshFolder}/{mapName}_{mesh.name}.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);

                var go = new GameObject(frozen ? "Lake Ice" : "Streams");
                go.transform.SetParent(group, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = frozen
                    ? FlightTestSceneBuilder.Materials.Mat("Env_LakeIce", Color.white, Texture(IcePath, IceTexture), Vector2.one, 0.4f)
                    : FlightTestSceneBuilder.Materials.Mat("Env_StreamWater", Color.white, Texture(StreamPath, StreamTexture), Vector2.one, 0.6f);
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (frozen)
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                go.isStatic = true;
            }
        }

        /// <summary>
        /// One mesh for <paramref name="ways"/>: each a flat-across ribbon at its water level (plus <paramref name="lift"/>)
        /// reaching <paramref name="margin"/> m under the banks, with a half-disc fan closing each end. U runs across;
        /// V along, a texture's length every <paramref name="repeat"/> m (0: every two widths).
        /// </summary>
        static Mesh Ribbons(List<Way> ways, float lift, float margin, float repeat)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            const int across = 7, fan = 8;
            foreach (var way in ways)
            {
                var line = way.Line;
                int n = line.Count;
                float v = 0f;
                float Edge(int i) => way.HalfWidth[i] + margin;
                Vector2 Dir(int i) => (line[Mathf.Min(i + 1, n - 1)] - line[Mathf.Max(i - 1, 0)]).normalized;
                float VScale(int i) => repeat > 0f ? repeat : Edge(i) * 4f;
                for (int i = 0; i < n; i++)
                {
                    var dir = Dir(i);
                    var side = new Vector2(dir.y, -dir.x);
                    if (i > 0)
                        v += Vector2.Distance(line[i - 1], line[i]) / VScale(i);
                    for (int a = 0; a < across; a++)
                    {
                        float u = a / (float)(across - 1);
                        var p = line[i] + side * ((u - 0.5f) * 2f * Edge(i));
                        verts.Add(new Vector3(p.x, way.Level[i] + lift, p.y));
                        uvs.Add(new Vector2(u, v));
                    }
                    if (i == 0)
                        continue;
                    for (int a = 0; a < across - 1; a++)
                    {
                        int p0 = verts.Count - 2 * across + a, p1 = p0 + 1, q0 = p0 + across, q1 = q0 + 1;
                        tris.AddRange(new[] { p0, q0, p1, p1, q0, q1 });
                    }
                }
                // The ends: a half disc out past each end point, fanned from its middle.
                foreach (bool start in new[] { true, false })
                {
                    int i = start ? 0 : n - 1;
                    var dir = Dir(i) * (start ? -1f : 1f);
                    var side = new Vector2(dir.y, -dir.x);
                    float r = Edge(i), y = way.Level[i] + lift, v0 = start ? 0f : v, scale = VScale(i);
                    int centre = verts.Count;
                    verts.Add(new Vector3(line[i].x, y, line[i].y));
                    uvs.Add(new Vector2(0.5f, v0));
                    for (int k = 0; k <= fan; k++)
                    {
                        float ang = Mathf.PI * k / fan;
                        var off = side * Mathf.Cos(ang) * r + dir * Mathf.Sin(ang) * r;
                        var p = line[i] + off;
                        verts.Add(new Vector3(p.x, y, p.y));
                        float along = Vector2.Dot(off, dir) / scale * (start ? -1f : 1f);
                        uvs.Add(new Vector2(0.5f + Vector2.Dot(off, side) / (2f * r) * (start ? -1f : 1f), v0 + along));
                    }
                    for (int k = 0; k < fan; k++)
                        tris.AddRange(start
                            ? new[] { centre, centre + 1 + k, centre + 2 + k }
                            : new[] { centre, centre + 2 + k, centre + 1 + k });
                }
            }
            // Face every triangle up, whichever way round it was wound.
            for (int t = 0; t < tris.Count; t += 3)
            {
                Vector3 a = verts[tris[t]], b = verts[tris[t + 1]], c = verts[tris[t + 2]];
                if (Vector3.Cross(b - a, c - a).y < 0f)
                    (tris[t + 1], tris[t + 2]) = (tris[t + 2], tris[t + 1]);
            }
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // ------------------------------------------------------------------------------------------ textures

        const string StreamPath = FlightTestSceneBuilder.TexturesFolder + "/Water_Stream.png";
        const string IcePath = FlightTestSceneBuilder.TexturesFolder + "/Water_LakeIce.png";

        static Texture2D Texture(string path, System.Func<Texture2D> make)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null)
                return tex;
            var t = make();
            File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Tileable value noise on a <paramref name="period"/>-cell lattice over the unit square.</summary>
        static float Noise(float u, float v, int period, int seed)
        {
            float x = u * period, y = v * period;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            float H(int i, int j)
            {
                i = ((i % period) + period) % period;
                j = ((j % period) + period) % period;
                uint h = (uint)(i * 374761393 + j * 668265263 + seed * 982451653);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xffff) / 65535f;
            }
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            return Mathf.Lerp(Mathf.Lerp(H(x0, y0), H(x0 + 1, y0), fx), Mathf.Lerp(H(x0, y0 + 1), H(x0 + 1, y0 + 1), fx), fy);
        }

        /// <summary>A cold mountain stream across u: shelves of ice along both edges, dark running water between with pale ripples streaming along v.</summary>
        static Texture2D StreamTexture()
        {
            const int w = 64, h = 256;
            var t = new Texture2D(w, h, TextureFormat.RGB24, false);
            Color deep = new(0.09f, 0.19f, 0.23f), shallow = new(0.16f, 0.30f, 0.33f), ripple = new(0.42f, 0.56f, 0.60f);
            Color ice = new(0.80f, 0.88f, 0.93f), snow = new(0.93f, 0.95f, 0.97f);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                float edge = Mathf.Min(u, 1f - u);
                float shelf = 0.13f + 0.09f * Noise(u < 0.5f ? 0.1f : 0.9f, v, 16, 3) + 0.03f * Noise(u, v, 64, 5);
                var c = Color.Lerp(deep, shallow, Mathf.Clamp01((0.5f - edge) * 2.2f));
                // Ripples: streaks long along v, narrow across u.
                float streak = Noise(u * 0.5f, v * 0.125f, 16, 9) * Noise(u, v, 32, 11);
                c = Color.Lerp(c, ripple, Mathf.Clamp01((streak - 0.42f) * 3f));
                if (edge < shelf)
                    c = Color.Lerp(ice, snow, Noise(u, v, 32, 13) * Mathf.Clamp01((shelf - edge) * 25f));
                else if (edge < shelf + 0.02f)
                    c = Color.Lerp(snow, c, (edge - shelf) / 0.02f); // a rim of froth
                t.SetPixel(x, y, c);
            }
            t.Apply();
            return t;
        }

        /// <summary>A lake's ice: pale blue-grey, darker where it's clear, drifts of snow across it and a web of cracks.</summary>
        static Texture2D IceTexture()
        {
            const int s = 256;
            var t = new Texture2D(s, s, TextureFormat.RGB24, false);
            Color clear = new(0.55f, 0.68f, 0.76f), milky = new(0.78f, 0.86f, 0.91f), snow = new(0.94f, 0.96f, 0.98f), crack = new(0.40f, 0.53f, 0.62f);
            for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float u = (x + 0.5f) / s, v = (y + 0.5f) / s;
                float n = Noise(u, v, 4, 1) * 0.6f + Noise(u, v, 8, 2) * 0.3f + Noise(u, v, 32, 3) * 0.1f;
                var c = Color.Lerp(clear, milky, Mathf.Clamp01((n - 0.3f) * 2f));
                float drift = Noise(u, v, 6, 4) * 0.7f + Noise(u, v, 24, 5) * 0.3f;
                c = Color.Lerp(c, snow, Mathf.Clamp01((drift - 0.55f) * 6f));
                // Cracks: the ridges of a cellular-ish noise where two values cross.
                float a = Noise(u, v, 10, 6), b = Noise(u, v, 10, 7);
                float k = Mathf.Abs(a - b);
                if (k < 0.018f)
                    c = Color.Lerp(crack, c, k / 0.018f);
                t.SetPixel(x, y, c);
            }
            t.Apply();
            return t;
        }
    }
}
