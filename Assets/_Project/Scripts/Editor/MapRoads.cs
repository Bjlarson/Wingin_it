using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using D = WingingIt.Editor.MapDresser;

namespace WingingIt.Editor
{
    /// <summary>
    /// Country roads on a heightmap map: each one found over a 16 m grid of the built terrain by the cheapest way (gentle
    /// grades, round the hills, off the water, the airfield pads and the landmarks), straightened where the straight line
    /// costs no more, smoothed, and laid as a dirt ribbon draped on the ground. A road ends where it meets one already
    /// laid, so they join into a network. Every road claims its strip (<see cref="D.ClaimBare"/>): nothing is built on it
    /// and the grass comes off it.
    /// </summary>
    internal sealed class MapRoads
    {
        const float Cell = 16f, Step = 5f;
        const string TexturePath = FlightTestSceneBuilder.TexturesFolder + "/Road_Dirt.png";

        readonly D _d;
        readonly int _n;
        readonly Vector2 _min;
        readonly float[] _height;
        readonly bool[] _open;
        readonly bool[] _road;
        readonly List<(List<Vector2> line, float width)> _laid = new();

        public float TotalLength { get; private set; }
        public int Count => _laid.Count;

        public MapRoads(D d)
        {
            _d = d;
            float reach = d.Map.boundaryRadius;
            _n = Mathf.CeilToInt(reach * 2f / Cell) + 1;
            _min = new Vector2(-reach, -reach);
            _height = new float[_n * _n];
            _open = new bool[_n * _n];
            _road = new bool[_n * _n];
            for (int j = 0; j < _n; j++)
            for (int i = 0; i < _n; i++)
            {
                var p = At(i, j);
                int k = j * _n + i;
                _height[k] = d.Ground(p);
                _open[k] = p.magnitude < reach - 100f && d.AboveSea(p) > 1.5f && d.OffPads(p) > 14f && d.OffLandmarks(p) > 70f
                    && d.Slope(p) < 24f;
            }
        }

        Vector2 At(int i, int j) => _min + new Vector2(i * Cell, j * Cell);

        int Index(Vector2 p)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt((p.x - _min.x) / Cell), 0, _n - 1);
            int j = Mathf.Clamp(Mathf.RoundToInt((p.y - _min.y) / Cell), 0, _n - 1);
            return j * _n + i;
        }

        /// <summary>Keeps every road out of a disc (a farmyard, a hamlet's green): the road stops at its rim instead.</summary>
        public void Block(Vector2 centre, float radius)
        {
            for (int k = 0; k < _open.Length; k++)
                if (Vector2.Distance(At(k % _n, k / _n), centre) < radius)
                    _open[k] = false;
        }

        /// <summary>True once a road has been laid within a cell of <paramref name="p"/>.</summary>
        public bool OnNetwork(Vector2 p) => _road[Index(p)];

        /// <summary>The straight-line distance (m) from <paramref name="p"/> to the nearest laid road (infinite before the first).</summary>
        public float DistanceToNetwork(Vector2 p)
        {
            float best = float.PositiveInfinity;
            foreach (var (line, _) in _laid)
                foreach (var q in line)
                    best = Mathf.Min(best, Vector2.Distance(p, q));
            return best;
        }

        /// <summary>
        /// The cost of driving from cell <paramref name="a"/> to cell <paramref name="b"/>: distance, much more on a steep
        /// grade, a little more across a slope.
        /// </summary>
        float StepCost(int a, int b, float length)
        {
            float grade = Mathf.Abs(_height[b] - _height[a]) / length;
            float cost = length * (1f + 60f * grade * grade);
            if (grade > 0.14f)
                cost += length * 25f;
            return cost;
        }

        /// <summary>
        /// The cheapest road from any of <paramref name="starts"/> to a cell <paramref name="goal"/> accepts, as world
        /// points from start to goal; null when there's none within <paramref name="maxCost"/>.
        /// </summary>
        List<Vector2> Search(IEnumerable<Vector2> starts, System.Func<int, bool> goal, float maxCost)
        {
            var cost = new float[_n * _n];
            var from = new int[_n * _n];
            for (int k = 0; k < cost.Length; k++)
            {
                cost[k] = float.PositiveInfinity;
                from[k] = -1;
            }
            var open = new SortedSet<(float, int)>();
            foreach (var s in starts)
            {
                int k = Index(s);
                if (!_open[k] || cost[k] == 0f)
                    continue;
                cost[k] = 0f;
                open.Add((0f, k));
            }
            int end = -1;
            while (open.Count > 0)
            {
                var (c, k) = open.Min;
                open.Remove(open.Min);
                if (c > cost[k])
                    continue;
                if (c > maxCost)
                    break;
                if (goal(k))
                {
                    end = k;
                    break;
                }
                int i = k % _n, j = k / _n;
                for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    if (di == 0 && dj == 0)
                        continue;
                    int ni = i + di, nj = j + dj;
                    if (ni < 0 || nj < 0 || ni >= _n || nj >= _n)
                        continue;
                    int nk = nj * _n + ni;
                    if (!_open[nk])
                        continue;
                    float nc = c + StepCost(k, nk, di != 0 && dj != 0 ? Cell * 1.41421f : Cell);
                    if (nc < cost[nk])
                    {
                        open.Remove((cost[nk], nk));
                        cost[nk] = nc;
                        from[nk] = k;
                        open.Add((nc, nk));
                    }
                }
            }
            if (end < 0)
                return null;
            var cells = new List<int>();
            for (int k = end; k >= 0; k = from[k])
                cells.Add(k);
            cells.Reverse();
            return Straighten(cells);
        }

        /// <summary>The cost of the straight line from <paramref name="a"/> to <paramref name="b"/>, or infinity when it crosses closed ground.</summary>
        float LineCost(Vector2 a, Vector2 b)
        {
            float length = Vector2.Distance(a, b), total = 0f;
            int samples = Mathf.Max(1, Mathf.CeilToInt(length / (Cell * 0.5f)));
            float prev = _d.Ground(a);
            for (int s = 1; s <= samples; s++)
            {
                var p = Vector2.Lerp(a, b, s / (float)samples);
                if (!_open[Index(p)])
                    return float.PositiveInfinity;
                float h = _d.Ground(p), seg = length / samples, grade = Mathf.Abs(h - prev) / seg;
                total += seg * (1f + 60f * grade * grade) + (grade > 0.14f ? seg * 25f : 0f);
                prev = h;
            }
            return total;
        }

        /// <summary>Pulls the grid's staircase taut: from each kept point, on to the furthest one the straight line reaches no dearer.</summary>
        List<Vector2> Straighten(List<int> cells)
        {
            var pts = cells.ConvertAll(k => At(k % _n, k / _n));
            var along = new float[pts.Count];
            for (int s = 1; s < pts.Count; s++)
                along[s] = along[s - 1] + LineCost(pts[s - 1], pts[s]);
            var kept = new List<Vector2> { pts[0] };
            int at = 0;
            while (at < pts.Count - 1)
            {
                int next = at + 1;
                for (int t = Mathf.Min(pts.Count - 1, at + 40); t > at + 1; t--)
                    if (LineCost(pts[at], pts[t]) <= (along[t] - along[at]) * 1.03f + 1f)
                    {
                        next = t;
                        break;
                    }
                kept.Add(pts[next]);
                at = next;
            }
            return kept;
        }

        /// <summary>Three rounds of corner cutting (the ends stay put), then points every <see cref="Step"/> m.</summary>
        static List<Vector2> Smooth(List<Vector2> pts)
        {
            for (int round = 0; round < 3 && pts.Count > 2; round++)
            {
                var next = new List<Vector2> { pts[0] };
                for (int s = 0; s < pts.Count - 1; s++)
                {
                    next.Add(Vector2.Lerp(pts[s], pts[s + 1], 0.25f));
                    next.Add(Vector2.Lerp(pts[s], pts[s + 1], 0.75f));
                }
                next.Add(pts[^1]);
                pts = next;
            }
            var even = new List<Vector2> { pts[0] };
            float carry = 0f;
            for (int s = 0; s < pts.Count - 1; s++)
            {
                Vector2 a = pts[s], b = pts[s + 1];
                float len = Vector2.Distance(a, b), t = Step - carry;
                for (; t <= len; t += Step)
                    even.Add(Vector2.Lerp(a, b, t / len));
                carry = len - (t - Step);
            }
            if (Vector2.Distance(even[^1], pts[^1]) > 0.5f)
                even.Add(pts[^1]);
            return even;
        }

        /// <summary>
        /// A road from any of <paramref name="starts"/> to the nearest of <paramref name="ends"/> (or, with none, to the
        /// network), <paramref name="width"/> m wide. With a <paramref name="hub"/> the road runs on in from its start
        /// to the hub's rim (a farm gate). Returns its points (first one at a start), or null when none is found.
        /// </summary>
        public List<Vector2> Connect(IReadOnlyCollection<Vector2> starts, IReadOnlyCollection<Vector2> ends, float width,
            float maxCost = 15000f, (Vector2 centre, float radius)? hub = null)
        {
            System.Func<int, bool> goal;
            if (ends != null && ends.Count > 0)
            {
                var set = new HashSet<int>();
                foreach (var e in ends)
                    set.Add(Index(e));
                goal = set.Contains;
            }
            else
                goal = k => _road[k];
            var path = Search(starts, goal, maxCost);
            if (path == null || path.Count < 2)
                return null;
            if (hub is { } h)
                path.Insert(0, h.centre + (path[0] - h.centre).normalized * h.radius);
            return Lay(path, width);
        }

        /// <summary>Lays a road along <paramref name="points"/> (smoothed), claims its strip and marks it on the grid.</summary>
        public List<Vector2> Lay(List<Vector2> points, float width)
        {
            var line = Smooth(points);
            for (int s = 0; s < line.Count; s++)
            {
                if (s % 2 == 0 || s == line.Count - 1)
                    _d.ClaimBare(line[s], width * 0.5f + 1.5f);
                int k = Index(line[s]);
                _road[k] = true;
                if (s > 0)
                    TotalLength += Vector2.Distance(line[s - 1], line[s]);
            }
            _laid.Add((line, width));
            return line;
        }

        /// <summary>One mesh for every road, draped on the ground (each road a hair higher than the last, so joins don't flicker).</summary>
        public GameObject Build(Transform parent, string meshPath)
        {
            if (_laid.Count == 0)
                return null;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            const int across = 5;
            for (int r = 0; r < _laid.Count; r++)
            {
                var (line, width) = _laid[r];
                float lift = 0.3f + 0.02f * (r % 8), v = 0f;
                for (int s = 0; s < line.Count; s++)
                {
                    var dir = (line[Mathf.Min(s + 1, line.Count - 1)] - line[Mathf.Max(s - 1, 0)]).normalized;
                    var side = new Vector2(dir.y, -dir.x);
                    if (s > 0)
                        v += Vector2.Distance(line[s - 1], line[s]) / (width * 2f);
                    int row = verts.Count;
                    for (int a = 0; a < across; a++)
                    {
                        float u = a / (float)(across - 1);
                        var p = line[s] + side * ((u - 0.5f) * width);
                        verts.Add(new Vector3(p.x, _d.Ground(p) + lift, p.y));
                        uvs.Add(new Vector2(u, v));
                    }
                    if (s == 0)
                        continue;
                    for (int a = 0; a < across - 1; a++)
                    {
                        int p0 = row - across + a, p1 = p0 + 1, q0 = row + a, q1 = q0 + 1;
                        tris.AddRange(new[] { p0, q0, p1, p1, q0, q1 });
                    }
                }
            }
            var mesh = new Mesh { name = "Roads", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);

            var go = new GameObject("Roads");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = FlightTestSceneBuilder.Materials.Mat("Env_RoadDirt", Color.white, RoadTexture(), Vector2.one, 0.05f);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.isStatic = true;
            return go;
        }

        /// <summary>A packed-dirt lane across u (grassy verges, two wheel ruts, a crown between), repeating along v.</summary>
        static Texture2D RoadTexture()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            if (tex != null)
                return tex;
            const int w = 64, h = 128;
            var t = new Texture2D(w, h, TextureFormat.RGB24, false);
            var rng = new System.Random(77);
            Color dirt = new(0.66f, 0.55f, 0.40f), rut = new(0.53f, 0.43f, 0.31f), crown = new(0.62f, 0.58f, 0.40f), verge = new(0.46f, 0.52f, 0.30f);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float edge = Mathf.Min(u, 1f - u);
                var c = dirt;
                float ruts = Mathf.Min(Mathf.Abs(u - 0.3f), Mathf.Abs(u - 0.7f));
                if (ruts < 0.07f)
                    c = Color.Lerp(rut, dirt, ruts / 0.07f);
                else if (Mathf.Abs(u - 0.5f) < 0.06f)
                    c = Color.Lerp(crown, dirt, Mathf.Abs(u - 0.5f) / 0.06f);
                float wobble = 0.02f * Mathf.Sin(y * 0.29f) + 0.015f * Mathf.Sin(y * 0.71f + 1.3f);
                if (edge < 0.12f + wobble)
                    c = Color.Lerp(verge, c, Mathf.Clamp01((edge - 0.04f) / (0.08f + wobble)));
                float speck = 0.92f + 0.16f * (float)rng.NextDouble();
                t.SetPixel(x, y, new Color(c.r * speck, c.g * speck, c.b * speck));
            }
            File.WriteAllBytes(TexturePath, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(TexturePath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
        }
    }
}
