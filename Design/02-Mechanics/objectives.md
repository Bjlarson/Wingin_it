# Objectives

Status: Draft
Last updated: 2026-11-01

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

#### Supply drops (built 2026-11-01)

Built in **Teams**, on every map, with no level setup: the spots are picked at runtime.

- **Schedule:** the first crate comes down **45 s** into play, then one every **75 s**, at most **2** out at once (a drop due while two are out waits for one to go).
- **Where:** a random spot inside 75% of the flight boundary's radius, at least **1.2 km** from both home fields and **900 m** from the last drop (when the map has room; otherwise the try furthest from the homes). The crate appears **300 m** over whatever is under the spot (terrain, a roof, or the sea) and comes down under a yellow-and-white parachute at **6 m/s** (50 s). Once down it lies by its collapsed canopy with smoke rising, and is gone **30 s** later if nobody takes it.
- **Taking it:** the first plane to fly within **30 m** of the crate (the nearest, if several) takes it, falling or on the ground. No landing, no team restriction.
- **Contents (decided for now):** a **full repair and rearm** in the air (every part, all HP and all ammo, as an airfield repair: `PlaneHealth.RestoreAll`) and **50** points to the pilot and its team. No temporary buff yet.
- **HUD** (`FlightHUD.Supply.cs`, reads `SupplyWorld.Active`, so online too): a callout when a crate appears ("SUPPLY DROP: NORTH-EAST", from the middle of the map) and when one is taken ("SUPPLIES: REPAIRED AND REARMED" / "WE GOT THE SUPPLIES" / "EAST GOT THE SUPPLIES"); an amber crate mark with SUPPLIES · distance over each crate in view; a crate mark on the minimap, with a ring pulsing out while it's still coming down.
- **Bots:** for each crate, the free bot nearest to it on each team (roster slot 4 and up, so not the Central or radar bots; not heading home) goes for it if it can get there before the crate is under 40 m and is within 3 km, flying straight through a point a little below it (`BotPilot.FlyThrough`). Once out it keeps on to that crate until it's taken, gone or under 40 m. Only an enemy in front within 300 m (a shot now) comes first.
- **Online:** the server runs it and sends a `SupplySync` once a second and whenever a crate comes or goes (`[Net] supply:` log lines; the match box text lists the crates and, on the server, the bots on a run with their distance to the crate). Local test (6 a side, 230 s, server + 2 clients): 3 crates dropped and all 3 taken by bots (two West, one East), the same crates, takers and scoreboard on all three peers. The repaired plane's HP and ammo reach its owner in the snapshots; clients only move the crates down between syncs.
- **Code:** `Match/SupplyRules` (schedule, fall, spots, who takes it, score), `Match/SupplyWorld` (the crates, ticked by `MatchManager` or `NetMatch`), `World/SupplyCrate` (the picture, from `Resources/SupplyCrate.prefab`, built by `SupplyCrateBuilder` from the pilot's parachute), `MatchMode.SupplyDrops` (Teams only; off for the Teams scoring inside Banner and Domination).
- **Tests:** EditMode `SupplyRulesTests` (8); PlayMode `TeamsSupplyTests` (4: on schedule and clear of the homes, flying through repairs/rearms/scores, an untaken crate goes after landing, a free bot flies through one and sees the run through).
- **To judge in a playtest:** whether a full repair is too strong (it saves a plane that would otherwise fly home to land), whether 30 m is too easy or too hard to hit at speed, and whether crates pull fights off the middle.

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
- [x] Supply drop frequency and contents? **Every 75 s (first at 45 s), at most 2 out; a full repair and rearm plus 50 points** (built 2026-11-01, to judge in a playtest)
- [ ] Do objectives exist in FFA, or only in team modes? So far only in Teams (Central, radar, supply drops); the other modes have their own objective
