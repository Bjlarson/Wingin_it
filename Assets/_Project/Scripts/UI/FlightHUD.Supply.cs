using UnityEngine;
using WingingIt.Flight;
using WingingIt.Match;
using WingingIt.World;
using static WingingIt.UI.GlassGUI;

namespace WingingIt.UI
{
    // Supply drops (Teams): a crate mark over each crate in view with its distance, the crates on the minimap, and
    // callouts when one comes down and when one's taken. Reads SupplyWorld.Active, so it works the same online.
    public partial class FlightHUD
    {
        SupplyWorld _supplyWorld;

        /// <summary>The match's supply drops, or null outside a mode that plays them. Follows the world across matches.</summary>
        SupplyWorld Supplies
        {
            get
            {
                var world = match != null && match.IsDismissed ? null : SupplyWorld.Active;
                if (world != _supplyWorld)
                {
                    if (_supplyWorld != null)
                    {
                        _supplyWorld.DropAppeared -= OnSupplyDropped;
                        _supplyWorld.DropTaken -= OnSupplyTaken;
                    }
                    _supplyWorld = world;
                    if (_supplyWorld != null)
                    {
                        _supplyWorld.DropAppeared += OnSupplyDropped;
                        _supplyWorld.DropTaken += OnSupplyTaken;
                    }
                }
                return world;
            }
        }

        void OnSupplyDropped(SupplyDrop drop)
        {
            if (plane == null)
                return;
            var boundary = FlightBoundary.Active;
            Vector3 middle = boundary != null ? boundary.Center : Vector3.zero;
            AddCallout(HudText.SupplyDropCallout(new Vector2(drop.Ground.x - middle.x, drop.Ground.z - middle.z)), HudText.Tone.Neutral);
        }

        void OnSupplyTaken(SupplyDrop drop, PlaneController taker, int team)
        {
            if (plane == null)
                return;
            AddCallout(HudText.SupplyTakenCallout(team, plane.Team, taker == plane, TeamName(team), out var tone), tone);
        }

        void DrawSupplies(float scale, float width)
        {
            var world = Supplies;
            if (world == null || viewCamera == null || !plane.IsAlive || plane.IsGrounded || _approach.OnApproach)
                return;
            foreach (var drop in world.Drops)
            {
                Vector3 sp = viewCamera.WorldToScreenPoint(drop.Position + Vector3.up * 3f);
                if (sp.z <= 0f)
                    continue;
                Vector2 at = new Vector2(sp.x, Screen.height - sp.y) / scale;
                if (at.x < 60f || at.x > width - 60f || at.y < 160f || at.y > _height - 230f)
                    continue;
                float distance = Vector3.Distance(plane.Position, drop.Position);
                Color color = Alpha(Amber, 0.92f);
                CrateMark(at, distance < world.Rules.GrabRadius * 8f ? 14f : 11f, color);
                string label = $"SUPPLIES  ·  {HudText.Distance(distance)}";
                _g.Shadowed(new Rect(at.x - 130f, at.y + 16f, 260f, 18f), label, _g.Hint, 2f, TextAnchor.MiddleCenter, color, 0.8f);
            }
        }

        /// <summary>Crates on the minimap: a crate mark with a ring pulsing out from it while it's still coming down.</summary>
        void DrawSupplyMapMarks(Rect map, float turn)
        {
            var world = Supplies;
            if (world == null)
                return;
            foreach (var drop in world.Drops)
            {
                Vector2 p = HudMath.MapPoint(drop.Position, _mapCenter, _mapRadius, map, turn);
                if (!map.Contains(p))
                    continue;
                CrateMark(p, 6f, Amber);
                if (!drop.Landed)
                {
                    float r = 8f + 5f * Mathf.Repeat(Time.time, 1f);
                    _g.RoundStroke(new Rect(p.x - r, p.y - r, r * 2f, r * 2f), r, 1.5f, Alpha(Amber, 0.8f * (1f - Mathf.Repeat(Time.time, 1f))));
                }
            }
        }

        /// <summary>The crate symbol: a square outline <paramref name="half"/> from its centre, with a cross strap.</summary>
        void CrateMark(Vector2 at, float half, Color color)
        {
            var box = new Rect(at.x - half, at.y - half, half * 2f, half * 2f);
            _g.RoundStroke(box, 2f, 2f, color);
            _g.Fill(new Rect(at.x - 1f, box.y + 2f, 2f, box.height - 4f), color);
            _g.Fill(new Rect(box.x + 2f, at.y - 1f, box.width - 4f, 2f), color);
        }
    }
}
