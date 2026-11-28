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
    /// and the grass comes off it. With the map's <see cref="MapWaterways"/> roads keep off the lakes and cross a stream
    /// only where they must, on a timber bridge; <see cref="Bench"/> levels a road's bed across the slope it climbs.
    /// </summary>
    internal sealed class MapRoads
    {
        const float Cell = 16f, Step = 5f;
        /// <summary>The extra cost of each metre driven over a stream or its banks, so a road crosses once and straight.</summary>
        const float WetCost = 40f;

        readonly D _d;
        readonly int _n;
        readonly Vector2 _min;
        readonly float[] _height;
        readonly bool[] _open;
        readonly bool[] _road;
        readonly bool[] _wet;
        readonly string _style;
        readonly MapWaterways _water;
        readonly List<(List<Vector2> line, float width)> _laid = new();

        public float TotalLength { get; private set; }
        public int Count => _laid.Count;

        /// <param name="style">The surface: "Dirt" (a packed-earth lane) or "Snow" (ploughed snow over gravel).</param>
        /// <param name="benchSlope">
        /// 0: a road keeps to ground under 24 degrees, as the terrain measures it. Otherwise the steepest ground (degrees,
        /// measured across the 16 m grid, so small rough patches don't count) a road may be cut across with
        /// <see cref="Bench"/>: for the mountains, where little is gentler than that.
        /// </param>
        public MapRoads(D d, string style = "Dirt", MapWaterways water = null, float benchSlope = 0f)
        {
            _d = d;
            _style = style;
            _water = water;
            float reach = d.Map.boundaryRadius;
            _n = Mathf.CeilToInt(reach * 2f / Cell) + 1;
            _min = new Vector2(-reach, -reach);
            _height = new float[_n * _n];
            _open = new bool[_n * _n];
            _road = new bool[_n * _n];
            _wet = new bool[_n * _n];
            for (int k = 0; k < _height.Length; k++)
                _height[k] = d.Ground(At(k % _n, k / _n));
            for (int j = 0; j < _n; j++)
            for (int i = 0; i < _n; i++)
            {
                var p = At(i, j);
                int k = j * _n + i;
                _open[k] = p.magnitude < reach - 100f && d.AboveSea(p) > 1.5f && d.OffPads(p) > 14f && d.OffLandmarks(p) > 70f
                    && (benchSlope > 0f ? GridSlope(i, j) < benchSlope : d.Slope(p) < 24f);
                if (water != null && water.OffWater(p, out var way, out _) < MapWaterways.Bank)
                {
                    if (way.Spec.Frozen)
                        _open[k] = false;
                    else
                        _wet[k] = true;
                }
            }
        }

        /// <summary>The ground's slope (degrees) at grid cell (i, j), from its neighbours' heights 16 m either way.</summary>
        float GridSlope(int i, int j)
        {
            int i0 = Mathf.Max(0, i - 1), i1 = Mathf.Min(_n - 1, i + 1), j0 = Mathf.Max(0, j - 1), j1 = Mathf.Min(_n - 1, j + 1);
            float gx = (_height[j * _n + i1] - _height[j * _n + i0]) / ((i1 - i0) * Cell);
            float gz = (_height[j1 * _n + i] - _height[j0 * _n + i]) / ((j1 - j0) * Cell);
            return Mathf.Atan(Mathf.Sqrt(gx * gx + gz * gz)) * Mathf.Rad2Deg;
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
            if (_wet[b])
                cost += length * WetCost;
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
                int k = Index(p);
                if (!_open[k])
                    return float.PositiveInfinity;
                float h = _d.Ground(p), seg = length / samples, grade = Mathf.Abs(h - prev) / seg;
                total += seg * (1f + 60f * grade * grade) + (grade > 0.14f ? seg * 25f : 0f) + (_wet[k] ? seg * WetCost : 0f);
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

        static List<Vector2> Smooth(List<Vector2> pts) => Smooth(pts, Step);

        /// <summary>Three rounds of corner cutting (the ends stay put), then points every <paramref name="step"/> m.</summary>
        internal static List<Vector2> Smooth(List<Vector2> pts, float step)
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
                float len = Vector2.Distance(a, b), t = step - carry;
                for (; t <= len; t += step)
                    even.Add(Vector2.Lerp(a, b, t / len));
                carry = len - (t - step);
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
            var bridges = new List<(Vector3 a, Vector3 b, float width)>();
            const int across = 5;
            for (int r = 0; r < _laid.Count; r++)
            {
                var (line, width) = _laid[r];
                var deck = Decks(line, width, bridges);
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
                        verts.Add(new Vector3(p.x, (float.IsNaN(deck[s]) ? _d.Ground(p) : deck[s]) + lift, p.y));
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
            renderer.sharedMaterial = FlightTestSceneBuilder.Materials.Mat($"Env_Road{_style}", Color.white, RoadTexture(_style), Vector2.one, 0.05f);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.isStatic = true;
            BuildBridges(go.transform, bridges);
            return go;
        }

        /// <summary>True on a stream (not a frozen lake) or close by on its banks: where a road goes over on a bridge.</summary>
        bool OverStream(Vector2 p, out float level)
        {
            level = 0f;
            return _water != null && _water.OffWater(p, out var way, out level) < MapWaterways.Bank * 0.6f && !way.Spec.Frozen;
        }

        /// <summary>
        /// The deck height at each of <paramref name="line"/>'s points where it crosses a stream (NaN elsewhere): straight
        /// from bank to bank, at least 1.5 m over the water. Each crossing is added to <paramref name="bridges"/>.
        /// </summary>
        float[] Decks(List<Vector2> line, float width, List<(Vector3 a, Vector3 b, float width)> bridges)
        {
            var deck = new float[line.Count];
            for (int k = 0; k < deck.Length; k++)
                deck[k] = float.NaN;
            for (int s = 0; s < line.Count;)
            {
                if (!OverStream(line[s], out float top))
                {
                    s++;
                    continue;
                }
                int a = s;
                for (; s < line.Count && OverStream(line[s], out float level); s++)
                    top = Mathf.Max(top, level);
                int ia = Mathf.Max(0, a - 1), ib = Mathf.Min(line.Count - 1, s);
                float ha = Mathf.Max(_d.Ground(line[ia]), top + 1.5f), hb = Mathf.Max(_d.Ground(line[ib]), top + 1.5f);
                for (int k = ia; k <= ib; k++)
                    deck[k] = Mathf.Lerp(ha, hb, (k - ia) / (float)Mathf.Max(1, ib - ia));
                bridges.Add((new Vector3(line[ia].x, ha, line[ia].y), new Vector3(line[ib].x, hb, line[ib].y), width));
            }
            return deck;
        }

        /// <summary>A timber bridge under each crossing: a deck slab just under the road and a railed side either way.</summary>
        static void BuildBridges(Transform parent, List<(Vector3 a, Vector3 b, float width)> bridges)
        {
            if (bridges.Count == 0)
                return;
            var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var timber = FlightTestSceneBuilder.Materials.Mat("Env_BridgeTimber", new Color(0.40f, 0.29f, 0.20f), null, null, 0.1f);
            var group = new GameObject("Bridges").transform;
            group.SetParent(parent, false);
            foreach (var (a, b, width) in bridges)
            {
                var rotation = Quaternion.LookRotation((b - a).normalized);
                float length = Vector3.Distance(a, b) + 4f;
                var bridge = new GameObject("Bridge").transform;
                bridge.SetParent(group, false);
                bridge.SetPositionAndRotation((a + b) * 0.5f, rotation);
                void Beam(string name, Vector3 local, Vector3 size)
                {
                    var beam = new GameObject(name);
                    beam.transform.SetParent(bridge, false);
                    beam.transform.localPosition = local;
                    beam.transform.localScale = size;
                    beam.AddComponent<MeshFilter>().sharedMesh = cube;
                    beam.AddComponent<MeshRenderer>().sharedMaterial = timber;
                    beam.isStatic = true;
                }
                Beam("Deck", new Vector3(0f, -0.2f, 0f), new Vector3(width + 1.6f, 0.9f, length));
                foreach (float side in new[] { -1f, 1f })
                {
                    Beam("Rail", new Vector3(side * (width * 0.5f + 0.6f), 0.85f, 0f), new Vector3(0.3f, 0.25f, length - 1f));
                    for (float z = -length * 0.5f + 1f; z <= length * 0.5f - 0.9f; z += 3f)
                        Beam("Post", new Vector3(side * (width * 0.5f + 0.6f), 0.55f, z), new Vector3(0.3f, 0.9f, 0.3f));
                }
            }
        }

        /// <summary>
        /// Levels each road's bed across the slope it climbs: the ground under the road is set to its centreline height,
        /// smoothed over ~60 m along it, easing back into the land over a <paramref name="shoulder"/> either side (a cut
        /// on the uphill side, a fill on the downhill). Leaves the pads and the streams' banks (the bridges) alone. Claims
        /// the shoulders, so the trees come off the cut. Call before <see cref="Build"/>, which drapes the road on the result.
        /// </summary>
        public void Bench(float shoulder = 12f)
        {
            var data = _d.Terrain.terrainData;
            var origin = _d.Terrain.transform.position;
            int res = data.heightmapResolution;
            float cell = data.size.x / (res - 1);
            var heights = data.GetHeights(0, 0, res, res);
            var weight = new float[res, res];
            var target = new float[res, res];
            foreach (var (line, width) in _laid)
            {
                int n = line.Count;
                var ground = new float[n];
                for (int s = 0; s < n; s++)
                    ground[s] = _d.Ground(line[s]);
                var profile = new float[n];
                for (int s = 0; s < n; s++)
                {
                    float sum = 0f;
                    int count = 0;
                    for (int k = Mathf.Max(0, s - 6); k <= Mathf.Min(n - 1, s + 6); k++, count++)
                        sum += ground[k];
                    profile[s] = sum / count;
                }
                float core = width * 0.5f + 1.5f, reach = core + shoulder;
                for (int s = 0; s < n - 1; s++)
                {
                    Vector2 a = line[s], ab = line[s + 1] - a;
                    int ix0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, a.x + ab.x) - reach - origin.x) / cell));
                    int ix1 = Mathf.Min(res - 1, Mathf.CeilToInt((Mathf.Max(a.x, a.x + ab.x) + reach - origin.x) / cell));
                    int iz0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, a.y + ab.y) - reach - origin.z) / cell));
                    int iz1 = Mathf.Min(res - 1, Mathf.CeilToInt((Mathf.Max(a.y, a.y + ab.y) + reach - origin.z) / cell));
                    for (int iz = iz0; iz <= iz1; iz++)
                    for (int ix = ix0; ix <= ix1; ix++)
                    {
                        var p = new Vector2(origin.x + ix * cell, origin.z + iz * cell);
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                        float d = Vector2.Distance(p, a + ab * t);
                        if (d >= reach)
                            continue;
                        float w = d <= core ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - core) / shoulder);
                        if (w > weight[iz, ix])
                        {
                            weight[iz, ix] = w;
                            target[iz, ix] = Mathf.Lerp(profile[s], profile[s + 1], t);
                        }
                    }
                }
                for (int s = 0; s < n; s += 3)
                    _d.ClaimBare(line[s], core + shoulder * 0.5f);
            }
            for (int iz = 0; iz < res; iz++)
            for (int ix = 0; ix < res; ix++)
            {
                if (weight[iz, ix] <= 0f)
                    continue;
                var p = new Vector2(origin.x + ix * cell, origin.z + iz * cell);
                if (_d.OffPads(p) < 2f || (_water != null && _water.OffWater(p, out _, out _) < MapWaterways.Bank + 3f))
                    continue;
                float h = origin.y + heights[iz, ix] * data.size.y;
                heights[iz, ix] = (Mathf.Lerp(h, target[iz, ix], weight[iz, ix]) - origin.y) / data.size.y;
            }
            data.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(data);
        }

        /// <summary>
        /// A lane across u, repeating along v. "Dirt": packed earth, grassy verges, two wheel ruts and a crown between.
        /// "Snow": ploughed snow packed hard, the gravel showing through in the ruts, drifts along the edges.
        /// </summary>
        static Texture2D RoadTexture(string style)
        {
            string path = $"{FlightTestSceneBuilder.TexturesFolder}/Road_{style}.png";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null)
                return tex;
            const int w = 64, h = 128;
            var t = new Texture2D(w, h, TextureFormat.RGB24, false);
            var rng = new System.Random(77);
            Color dirt = new(0.66f, 0.55f, 0.40f), rut = new(0.53f, 0.43f, 0.31f), crown = new(0.62f, 0.58f, 0.40f), verge = new(0.46f, 0.52f, 0.30f);
            if (style == "Snow")
            {
                dirt = new Color(0.80f, 0.81f, 0.83f);
                rut = new Color(0.52f, 0.49f, 0.46f);
                crown = new Color(0.88f, 0.90f, 0.92f);
                verge = new Color(0.95f, 0.97f, 0.99f);
            }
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
    }
}
