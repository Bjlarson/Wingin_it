using UnityEngine;
using WingingIt.Match;
using WingingIt.World;
using static WingingIt.UI.GlassGUI;

namespace WingingIt.UI
{
    // Radar stations (Teams): a chip per station beside the capture field chips (owner, capture %, CONTESTED), a marker
    // over each station in view, what's happening while flying in its capture zone, the station and what it sees on the
    // minimap, and a callout when one changes hands. Reads RadarWorld.Active, so it works the same online.
    public partial class FlightHUD
    {
        RadarWorld _radarWorld;

        /// <summary>The match's radar stations, or null outside a mode that plays them. Follows the world across matches.</summary>
        RadarWorld Radar
        {
            get
            {
                var world = match != null && match.IsDismissed ? null : RadarWorld.Active;
                if (world != _radarWorld)
                {
                    if (_radarWorld != null)
                        _radarWorld.Captured -= OnRadarCaptured;
                    _radarWorld = world;
                    if (_radarWorld != null)
                        _radarWorld.Captured += OnRadarCaptured;
                }
                return world != null && world.Board != null ? world : null;
            }
        }

        /// <summary>How many radar chips sit beside the field chips under the score bar.</summary>
        int RadarChipCount => Radar?.Board.FieldCount ?? 0;

        void OnRadarCaptured(FieldCapture c)
        {
            if (plane == null)
                return;
            bool you = false;
            foreach (var p in c.Pilots)
                you |= ReferenceEquals(p, plane);
            AddCallout(HudText.RadarCallout(c.Team, plane.Team, you, TeamName(c.Team), out var tone), tone);
        }

        void DrawRadar(float scale, float width)
        {
            var world = Radar;
            if (world == null)
                return;
            int fields = Fields?.Board.FieldCount ?? 0;
            for (int i = 0; i < world.Board.FieldCount; i++)
                DrawRadarChip(world, i, ChipX(fields + i, fields + world.Board.FieldCount, width));
            DrawRadarMarkers(world, scale, width);
            DrawRadarZone(world, width);
        }

        /// <summary>The left edge of chip <paramref name="slot"/> of <paramref name="count"/> centred under the score bar.</summary>
        static float ChipX(int slot, int count, float width) =>
            width / 2f - (count * FieldChipW + (count - 1) * FieldChipGap) / 2f + slot * (FieldChipW + FieldChipGap);

        /// <summary>A station's chip: a radar mark in the owner's colour, its name, and owner / capture % / CONTESTED.</summary>
        void DrawRadarChip(RadarWorld world, int i, float x)
        {
            var f = world.Board.Get(i);
            var chip = new Rect(x, 88f, FieldChipW, 42f);
            _g.Panel(chip, GlowRest, false);
            Color owner = OwnerColor(f.Owner);
            RadarMark(new Vector2(chip.x + 21f, chip.center.y), 9f, owner);

            var text = new Rect(chip.x + 40f, chip.y, chip.width - 48f, chip.height);
            _g.Tracked(new Rect(text.x, chip.y + 3f, text.width, 16f), "RADAR", _g.Hint, 1.5f, TextAnchor.MiddleLeft, Alpha(White, 0.7f), 0.75f);
            string status = HudText.FieldStatus(f.Owner != FieldBoard.Neutral ? TeamName(f.Owner) : null, f.Contested,
                f.CapturingTeam >= 0 ? TeamName(f.CapturingTeam) : null, f.Progress, false);
            Color statusColor = f.Contested ? Amber : f.CapturingTeam >= 0 && f.Progress > 0f ? TeamColor(f.CapturingTeam) : owner;
            if (f.Contested && !Settings.GameSettings.Blink(Time.time, 1.2f, 0.7f))
                statusColor = Alpha(statusColor, 0.55f);
            _g.Tracked(new Rect(text.x, chip.y + 19f, text.width, 20f), status, _g.Hint, 1.5f, TextAnchor.MiddleLeft, statusColor, 0.9f);

            if (f.CapturingTeam >= 0 && f.Progress > 0f)
            {
                var bar = new Rect(chip.x + 8f, chip.yMax - 5f, chip.width - 16f, 3f);
                _g.Fill(bar, Alpha(Color.white, 0.12f));
                _g.Fill(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(f.Progress), bar.height), TeamColor(f.CapturingTeam));
            }
        }

        /// <summary>A radar mark over each station in view, in the owner's colour, with RADAR and its distance. None on the ground.</summary>
        void DrawRadarMarkers(RadarWorld world, float scale, float width)
        {
            if (viewCamera == null || !plane.IsAlive || plane.IsGrounded || _approach.OnApproach)
                return;
            for (int i = 0; i < world.Stations.Count; i++)
            {
                var station = world.Stations[i];
                if (station == null)
                    continue;
                Vector3 sp = viewCamera.WorldToScreenPoint(station.Position + Vector3.up * world.Rules.ZoneCeiling);
                if (sp.z <= 0f)
                    continue;
                Vector2 at = new Vector2(sp.x, Screen.height - sp.y) / scale;
                if (at.x < 60f || at.x > width - 60f || at.y < 160f || at.y > _height - 230f)
                    continue;
                Color color = Alpha(OwnerColor(world.Board.Get(i).Owner), 0.9f);
                RadarMark(at, 13f, color);
                string label = $"RADAR  ·  {HudText.Distance(Vector3.Distance(plane.Position, station.Position))}";
                _g.Shadowed(new Rect(at.x - 130f, at.y + 18f, 260f, 18f), label, _g.Hint, 2f, TextAnchor.MiddleCenter, color, 0.8f);
            }
        }

        /// <summary>Flying in a station's capture zone: a bar under the chips filling with the capture, and what's happening.</summary>
        void DrawRadarZone(RadarWorld world, float width)
        {
            int i = world.ZoneOf(plane);
            if (i < 0)
                return;
            var f = world.Board.Get(i);
            bool undoing = f.CapturingTeam >= 0 && f.CapturingTeam != plane.Team && f.Progress > 0f;
            Color fill = f.Contested ? Amber : f.CapturingTeam >= 0 ? TeamColor(f.CapturingTeam) : TeamColor(plane.Team);
            float progress = f.CapturingTeam >= 0 ? Mathf.Clamp01(f.Progress) : f.Owner == plane.Team ? 1f : 0f;
            var bar = new Rect(width / 2f - 160f, 140f, 320f, 6f);
            _g.RoundFill(bar, 3f, Alpha(Color.white, 0.18f));
            if (progress > 0f)
                _g.RoundFill(new Rect(bar.x, bar.y, bar.width * progress, bar.height), 3f, fill);
            string hint = HudText.RadarZoneHint(plane.Team, f.Owner, f.CapturingTeam, f.Progress, f.Contested,
                f.CapturingTeam >= 0 ? TeamName(f.CapturingTeam) : null);
            Color hintColor = f.Contested ? Amber : undoing ? TeamColor(f.CapturingTeam) : Alpha(White, 0.92f);
            _g.Shadowed(new Rect(0f, bar.yMax + 4f, width, 20f), hint, _g.Hint, 2f, TextAnchor.MiddleCenter, hintColor, 0.9f);
        }

        /// <summary>
        /// Stations on the minimap: a radar mark in the owner's colour, a faint ring round what an owned one sees, and a
        /// pulsing ring while it's being taken.
        /// </summary>
        void DrawRadarMapMarks(Rect map, float turn)
        {
            var world = Radar;
            if (world == null)
                return;
            for (int i = 0; i < world.Stations.Count; i++)
            {
                var station = world.Stations[i];
                if (station == null)
                    continue;
                var f = world.Board.Get(i);
                Vector2 p = HudMath.MapPoint(station.Position, _mapCenter, _mapRadius, map, turn);
                if (f.Owner != FieldBoard.Neutral)
                {
                    float seen = world.Rules.RevealRadius / (_mapRadius * 2f) * map.width;
                    _g.RoundStroke(new Rect(p.x - seen, p.y - seen, seen * 2f, seen * 2f), seen, 1f, Alpha(TeamColor(f.Owner), 0.35f));
                }
                if (!map.Contains(p))
                    continue;
                RadarMark(p, 7f, OwnerColor(f.Owner));
                if (f.Contested || (f.CapturingTeam >= 0 && f.Progress > 0f))
                {
                    Color ring = f.Contested ? Amber : TeamColor(f.CapturingTeam);
                    float r = 9f + 4f * Mathf.Repeat(Time.time * 1.5f, 1f);
                    _g.RoundStroke(new Rect(p.x - r, p.y - r, r * 2f, r * 2f), r, 1.5f, Alpha(ring, 0.85f));
                }
            }
        }

        /// <summary>The radar symbol: a dot with a ring round it, <paramref name="radius"/> across the ring.</summary>
        void RadarMark(Vector2 at, float radius, Color color)
        {
            Circle(at, radius, 2f, color);
            float dot = radius * 0.6f;
            _g.RoundFill(new Rect(at.x - dot / 2f, at.y - dot / 2f, dot, dot), dot / 2f, color);
        }
    }
}
