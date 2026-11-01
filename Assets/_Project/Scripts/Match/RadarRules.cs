using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.Match
{
    /// <summary>
    /// Radar stations (Design/02-Mechanics/objectives.md#radar-stations-built-2026-10-31): a team takes a station by
    /// flying low over it, inside a cylinder <see cref="ZoneRadius"/> across its foot and <see cref="ZoneCeiling"/> high,
    /// with the airfields' capture rules (<see cref="FieldBoard"/>: faster with more planes, an enemy plane in the zone
    /// contests it, a different team first undoes the progress). Progress drains slowly (<see cref="DrainTime"/>) so a
    /// few passes add up for a plane that can't hold a tight circle. The owner sees every enemy within
    /// <see cref="RevealRadius"/> of the station (the minimap, the HUD's radar contacts and its bots' eyes) until it's
    /// taken back. A capture scores <see cref="CapturePoints"/> to the team and <see cref="PilotCapturePoints"/> to each
    /// pilot in the zone; holding it scores nothing, the vision is the prize. Pure, so the rules are EditMode-testable.
    /// </summary>
    public sealed class RadarRules
    {
        /// <summary>Horizontal radius of the capture zone round the station (m).</summary>
        public float ZoneRadius = 300f;
        /// <summary>Top of the capture zone above the station's foot (m): over the mast (156 m), low enough to be exposed.</summary>
        public float ZoneCeiling = 300f;
        /// <summary>Seconds for one plane in the zone to capture a station.</summary>
        public float CaptureTime = 8f;
        /// <summary>Seconds for a full capture's progress to drain away with nobody in the zone.</summary>
        public float DrainTime = 30f;
        /// <summary>The owner sees enemies within this distance of the station (m, flat).</summary>
        public float RevealRadius = 1800f;
        public int CapturePoints = 100;
        public int PilotCapturePoints = 50;
        /// <summary>The bot at this roster slot of each team flies the capture (Teams keeps 0 to 2 on Central).</summary>
        public int BotDutySlot = 3;
        /// <summary>A bot on radar duty circles this high over the station's foot (m): over the mast, inside the zone.</summary>
        public float BotOrbitHeight = 200f;
        /// <summary>...and this far out (m), so a wide turn still stays in the zone.</summary>
        public float BotOrbitRadius = 180f;
        /// <summary>A bot on radar duty fights only enemies this close to the station (m, flat).</summary>
        public float BotLeash = 800f;

        /// <summary>The stations of this match; null until the level's are known (<see cref="SetStations"/>).</summary>
        public FieldBoard Board { get; private set; }

        public void SetStations(int count) => Board = new FieldBoard(count)
        {
            CaptureTime = CaptureTime,
            DrainTime = DrainTime,
            TowerSlowdown = 0f,
        };

        /// <summary>True if <paramref name="plane"/> is inside the capture zone of the station standing at <paramref name="station"/>.</summary>
        public bool InZone(Vector3 plane, Vector3 station)
        {
            float dx = plane.x - station.x, dz = plane.z - station.z;
            return dx * dx + dz * dz <= ZoneRadius * ZoneRadius && plane.y - station.y <= ZoneCeiling;
        }

        /// <summary>True if a station at <paramref name="station"/> sees <paramref name="target"/> (flat distance).</summary>
        public static bool Sees(Vector3 station, float radius, Vector3 target)
        {
            float dx = target.x - station.x, dz = target.z - station.z;
            return dx * dx + dz * dz <= radius * radius;
        }

        /// <summary>The stations <paramref name="team"/> owns.</summary>
        public int StationsHeld(int team)
        {
            int held = 0;
            if (Board != null)
                for (int i = 0; i < Board.FieldCount; i++)
                    if (Board.Get(i).Owner == team)
                        held++;
            return held;
        }

        /// <summary>Scores the stations the board flipped this frame: 100 to the team and 50 to each capturing pilot.</summary>
        public void Apply(MatchScore score, IReadOnlyList<FieldCapture> captures)
        {
            foreach (var c in captures)
            {
                score.AwardPoints(c.Team, null, null, CapturePoints, "Radar captured");
                foreach (var p in c.Pilots)
                {
                    var pilot = score.Get(p);
                    if (pilot != null)
                        pilot.Captures++;
                    score.AwardPoints(c.Team, p, pilot?.Name, PilotCapturePoints, "Radar");
                }
            }
        }
    }
}
