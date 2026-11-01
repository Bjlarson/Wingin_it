# Objectives

Status: Draft
Last updated: 2026-10-31

## Summary

Objectives give players XP and team benefits without needing to win duels. They spread fights across the map and stop matches from turning into pure kill-chasing.

## Objective Types

### AI Convoys

- Ground vehicles moving along roads between regions
- Destroy for XP (bombs and rockets are effective)
- **Proposed:** convoys have light AA fire, so attacking them isn't free

### Supply Drops

- Spawn periodically around the map, announced to all players
- Contents (proposed): ammo restock, a temporary buff, or a small heal, plus bonus XP
- Creates hotspots where players converge to fight

### Radar Stations

- Capture by flying low through a capture zone, or by destroying the enemy station and holding the area
- Gives the owning team map vision (enemy icons on the minimap within a radius)

#### Radar stations (built 2026-10-31)

Built in **Teams**, on every map: the **Summit Radar** landmark (one per map, on the highest ground of its region) is the station (`World/RadarStation`, added by `MapLandmarkBuilder.SummitRadar`; `MapSceneBuilder.AddRadarStations` added it to the five built map scenes).

- **Capture: a low flyover.** A plane inside a cylinder 300 m in radius round the station's foot and up to 300 m above it (the mast is 156 m) counts as capturing it. The rules are the airfields' (`FieldBoard`): 8 s for one plane, +50% per extra plane up to 3, an enemy plane in the zone contests it (progress holds), and a different team first undoes the progress before building its own. Progress drains back over **30 s** with nobody in the zone (`FieldBoard.DrainTime`), so a plane that can't hold a tight circle still takes it in two or three passes. No landing, nothing to destroy.
- **Vision:** the owner sees every enemy within **1.8 km** (flat) of the station: on the minimap, as the HUD's green radar contacts, and to its bots (`PlaneAbility.IsRevealedTo`, the same reveal as the Support's radar). Clouds don't hide a revealed plane from radar, as before.
- **Score:** a capture pays **100** to the team and **50** to each pilot in the zone (CAP column). Holding it pays nothing: the vision is the prize.
- **HUD** (`FlightHUD.Radar.cs`, reads `RadarWorld.Active`, so online too): a RADAR chip beside the Central chip (owner, capture %, CONTESTED); a radar mark with RADAR · distance over the station in view; in the zone, a bar under the chips and "TAKING THE RADAR 45%" / "UNDOING EAST 30%" / "CONTESTED: ENEMY IN THE ZONE"; on the minimap the station in the owner's colour, a faint ring round what an owned station sees, a pulsing ring while it's being taken; callouts "WE TOOK THE RADAR: ENEMIES NEAR IT ON YOUR MAP" / "EAST TOOK THE RADAR: THEY SEE US NEAR IT".
- **Bots:** the bot in roster slot 3 of each team (`RadarRules.BotDutySlot`; Teams' slots 0 to 2 are on Central) flies to a station its team doesn't hold, or is losing, and circles 200 m over its foot at 180 m radius until it's taken, fighting only enemies within 800 m of it. Then it goes back to the usual patrol.
- **Online:** the server runs it and sends a `RadarSync` four times a second and on every capture (`[Net] radar:` log lines; the match box text lists the station and, on the server, the bots on radar duty).
- **Code:** `Match/RadarRules` (zone, reveal, score; a `FieldBoard`), `Match/RadarWorld` (the level's stations, ticked by `MatchManager` or `NetMatch`), `MatchMode.RadarStations` (Teams only; off for the Teams scoring inside Banner and Domination).
- **Tests:** EditMode `RadarRulesTests` (8); PlayMode `TeamsRadarTests` (3: starts neutral, a flyover takes it, scores and reveals an enemy 1.5 km out but not 2 km; the slot-3 bot flies over and takes it).
- **To judge in a playtest:** whether 1.8 km is worth the detour (the maps are 3.8 to 7.6 km across), whether the summit fights pull enough planes off the middle, and whether one bot a team is the right number.

### Airfield Capture

- Neutral or enemy airfields can be captured
- Team-wide benefits:
  - A forward repair point
  - A forward spawn point (proposed)
  - Passive team score trickle (proposed)
- Home airfields cannot be captured (proposed)
- **Built in Teams (2026-10-30):** the middle field (Central) is captured by landing, with Airfield Domination's rules; forward repair and spawn, 100 + 50 per pilot a capture and 5 points every 5 s held. See [match-modes](../01-Game-Design/match-modes.md#central-capture-in-teams-built-2026-10-30)

## Capture Mechanic (proposed)

- Fly within the zone's cylinder below an altitude ceiling
- More friendly planes inside = faster capture
- An enemy plane inside = contested (no progress)

## Open Questions

- [x] How do you capture something from the air? Low flyover, landing, or destroy-and-hold? **Airfields: landing** (decided in Phase 6.5). **Radar stations: low flyover** (built 2026-10-31)
- [ ] Supply drop frequency and contents?
- [ ] Do objectives exist in FFA, or only in team modes? So far only in Teams (Central, radar); the other modes have their own objective
