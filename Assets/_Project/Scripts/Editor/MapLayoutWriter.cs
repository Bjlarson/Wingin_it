using UnityEditor;
using UnityEngine;
using WingingIt.Maps;

namespace WingingIt.Editor
{
    /// <summary>
    /// Helpers for writing a heightmap map's definition by hand: airfields set at the height of the ground they stand
    /// on (the terrain builder then levels a pad there, <see cref="MapTerrainBuilder.PadHalfSize"/>), carriers out on
    /// open water, and approach lanes drawn in the field's own frame so they turn with it.
    /// </summary>
    internal static class MapLayoutWriter
    {
        /// <summary>The sea under a carrier and round it is at least this deep (m), so no shoal shows through by the hull.</summary>
        const float CarrierDepth = 4f;
        /// <summary>Open water kept round a carrier's footprint (m): no beach or rock right beside the hull.</summary>
        const float CarrierSeaRoom = 40f;
        /// <summary>How far (m) a carrier may be moved off the spot asked for to find open water.</summary>
        const float CarrierSearch = 900f;

        /// <summary>
        /// An airfield whose runway sits at the mean height of the map's raw ground over its pad (rounded to 0.5 m).
        /// Yaw 0 = landing heading north.
        /// </summary>
        public static AirfieldAnchor Airfield(MapDefinition map, Heightmap ground, string name, int team, bool home,
            bool capturable, bool twoWay, Vector2 position, float yaw)
        {
            float sum = 0f;
            int count = 0;
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            for (float v = -MapTerrainBuilder.PadHalfSize.y; v <= MapTerrainBuilder.PadHalfSize.y; v += 25f)
            for (float u = -MapTerrainBuilder.PadHalfSize.x; u <= MapTerrainBuilder.PadHalfSize.x; u += 25f)
            {
                Vector3 p = rotation * new Vector3(u, 0f, v);
                sum += map.GroundHeight(ground, position.x + p.x, position.y + p.z);
                count++;
            }
            return new AirfieldAnchor
            {
                name = name, team = team, home = home, capturable = capturable, twoWay = twoWay,
                position = position, yaw = yaw, elevation = Mathf.Round(sum / count * 2f) * 0.5f,
            };
        }

        /// <summary>
        /// A carrier (<see cref="AirfieldAnchor.carrier"/>) on the open water nearest <paramref name="position"/> that
        /// <paramref name="allowed"/> accepts (and well inside the flight boundary), keeping <paramref name="yaw"/>; its
        /// runway is the flight deck, <see cref="CarrierBuilder.DeckHeight"/> above the sea. Null when there's no such
        /// water within <see cref="CarrierSearch"/> m.
        /// </summary>
        public static AirfieldAnchor Carrier(MapDefinition map, Heightmap ground, string name, int team, bool home,
            bool capturable, bool twoWay, Vector2 position, float yaw, System.Func<Vector2, bool> allowed = null)
        {
            for (float r = 0f; r <= CarrierSearch; r += 20f)
            {
                int steps = Mathf.Max(1, Mathf.CeilToInt(2f * Mathf.PI * r / 20f));
                for (int k = 0; k < steps; k++)
                {
                    float a = 2f * Mathf.PI * k / steps;
                    Vector2 c = position + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                    if (c.magnitude + 600f >= map.boundaryRadius || (allowed != null && !allowed(c)) || !OpenWater(map, ground, c, yaw))
                        continue;
                    if (r > 0f)
                        Debug.Log($"[Winging It] {name}: carrier moved {r:F0} m to open water ({c.x:F0}, {c.y:F0})");
                    return new AirfieldAnchor
                    {
                        name = name, team = team, home = home, capturable = capturable, twoWay = twoWay,
                        position = c, yaw = yaw, elevation = map.seaLevel + CarrierBuilder.DeckHeight, carrier = true,
                    };
                }
            }
            Debug.LogWarning($"[Winging It] {name}: no open water for a carrier within {CarrierSearch:F0} m");
            return null;
        }

        /// <summary>True when the sea is at least <see cref="CarrierDepth"/> m deep all over a carrier's footprint there and round it.</summary>
        public static bool OpenWater(MapDefinition map, Heightmap ground, Vector2 position, float yaw)
        {
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            Vector2 half = CarrierBuilder.FootprintHalfSize + Vector2.one * CarrierSeaRoom, mid = CarrierBuilder.FootprintCenter;
            for (float v = -half.y; v <= half.y; v += 20f)
            for (float u = -half.x; u <= half.x; u += 20f)
            {
                Vector3 p = rotation * new Vector3(mid.x + u, 0f, mid.y + v);
                if (map.GroundHeight(ground, position.x + p.x, position.y + p.z) > map.seaLevel - CarrierDepth)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// A lane into <paramref name="field"/> from points in its approach frame: x right of the landing heading, y
        /// along it (negative before the runway's middle; the final fix is ~900 m short of it). The far end's frame
        /// is turned round when <paramref name="reverseEnd"/>.
        /// </summary>
        public static LaneAnchor Lane(AirfieldAnchor field, string name, Color color, bool reverseEnd, params (float x, float y, float agl)[] local)
        {
            var rotation = Quaternion.Euler(0f, field.yaw + (reverseEnd ? 180f : 0f), 0f);
            var points = new LayoutPoint[local.Length];
            for (int i = 0; i < local.Length; i++)
            {
                Vector3 p = rotation * new Vector3(local[i].x, 0f, local[i].y);
                points[i] = new LayoutPoint(field.position + new Vector2(p.x, p.z), local[i].agl);
            }
            return new LaneAnchor { airfield = field.name, name = name, color = color, reverseEnd = reverseEnd, points = points };
        }

        /// <summary>A Ram Royale arena: a center patrol point and four round it, all at <paramref name="patrolAltitude"/> above the sea.</summary>
        public static ArenaAnchor RamArena(Vector2 center, float radius, float warning, float ceiling, float startRadius,
            float startAltitude, float patrolRadius, float patrolAltitude)
        {
            var areas = new LayoutPoint[5];
            areas[0] = new LayoutPoint(center, patrolAltitude);
            for (int i = 0; i < 4; i++)
            {
                Vector3 offset = Quaternion.Euler(0f, 45f + i * 90f, 0f) * Vector3.forward * patrolRadius;
                areas[i + 1] = new LayoutPoint(center + new Vector2(offset.x, offset.z), patrolAltitude);
            }
            return new ArenaAnchor
            {
                modeId = "RamRoyale", center = center, radius = radius, warning = warning, ceiling = ceiling,
                hardEdge = true, closeAirfields = true, airStart = true, startRadius = startRadius,
                startAltitude = startAltitude, startSlots = 16, fightAreas = areas,
            };
        }

        /// <summary>Saves the definition and logs what it holds and any layout problems.</summary>
        public static void Save(MapDefinition map)
        {
            EditorUtility.SetDirty(map);
            AssetDatabase.SaveAssets();
            var problems = map.layout.Validate();
            Debug.Log($"[Winging It] {map.displayName} definition written: {map.layout.airfields.Count} airfields, "
                + $"{map.layout.lanes.Count} lanes, {map.regions.areas.Count} regions, {map.landmarks.Count} landmarks, "
                + $"{map.sky.clouds.Count} cloud banks, {problems.Count} problems {string.Join("; ", problems)}");
        }
    }
}
