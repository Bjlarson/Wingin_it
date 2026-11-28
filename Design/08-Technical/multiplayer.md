# Multiplayer (Technical Notes)

Status: Draft
Last updated: 2026-10-30

## Summary

**Dedicated servers (decided).** Players connect to a game server that runs the match and is authoritative over everything: flight, hits, part damage, score, and coin payouts. Nobody plays on another player's machine.

## Known Requirements

- Full 3D, real-time aerial combat with fast-moving planes
- **Up to 16 players** per match, **~5-minute** matches, quick requeue
- **PC and mobile with cross-play**
- **Per-part damage** (body, wings, tail, engine) synced to all clients
- AI on the server: bots, convoys, AA guns
- Persistent accounts: coins, owned cosmetics, player level
- Free-to-play with in-app purchases
- **Solo, part-time developer:** minimize ops work and keep server costs under control

## Architecture

```
 Clients (PC / Mobile)
      │  inputs ▲ state snapshots
      ▼         │
 Dedicated Game Server (headless Unity build, Linux)
      │  match results (score → coins)
      ▼
 Backend services: Auth · Cloud Save · Economy · Matchmaker · IAP validation
```

- **Server-authoritative:** clients send inputs; the server simulates the planes, resolves hits per part, and broadcasts state.
- **Client prediction** for your own plane, plus interpolation for others.
- **Lag-compensated hit detection** on the server, with per-part hitboxes.
- **Bots run on the server** to fill empty slots.
- **Coin payouts come from the server** when a match ends, never from a client.

## Netcode (first slice built 2026-10-29)

**Library: Netcode for GameObjects 2.13.3** (decided). NGO 3.x needs Unity 6000.7; the project is on 6000.5. NGO has no built-in prediction, so the plane's prediction is our own, built on the flight model's fixed step.

- **Network seam.** `FlightInput` is the only thing a client sends. It is packed into 6 bytes (`PackedInput`). The owning client flies on the unpacked copy, so its prediction uses exactly the input the server gets.
- **Plane state.** `PlaneState` (in `PlaneController.Network.cs`) holds everything the sim carries from one step to the next, landing gear included. `CaptureState`, `RestoreState` and `Replay(input, dt)` save it, put it back, and run one more step outside FixedUpdate. A PlayMode test checks that restoring a midway state and replaying the same inputs ends exactly where the full run did (`PlaneStateReplayTests`).
- **Roles** (`SimRole`):
  - **Authority:** offline play, the server, a host's planes.
  - **Predicted:** a client's own plane. It never decides its own death, damage, rams or lost parts: a solid hit just stops it until the server says what happened.
  - **Interpolated:** everyone else's plane on a client. It isn't simulated, only posed from snapshots.
- **Per plane** (`Net/NetworkPlane`, a tiny network object that makes the real plane on spawn):
  - **Owner → server:** every physics step (50 Hz), an unreliable packet with the newest 4 numbered inputs, so a lost packet costs nothing.
  - **Server:** flies one queued input per step (`ServerInputQueue`). If none has arrived it repeats the last one; if more than 4 are waiting it drops the oldest.
  - **Server → all clients:** every 2nd step (25 Hz), an unreliable `PlaneSnapshot` with the full state, the last input flown, the server time and the life (alive or dead, and a spawn counter).
  - **Owner on a snapshot:** compares it with what its own prediction reached after that same input (`InputHistory`). Within 5 cm / 0.5° / 0.1 m/s nothing happens; otherwise it puts the server's state back and replays the inputs since.
  - **Correction smoothing:** the simulation and the rigidbody take a correction at once, but the model and the chase camera don't. They are drawn with an offset back to where they were, and the offset fades out evenly over 0.3 s (`CorrectionSmoother`; `PlaneController.RenderPosition` / `RenderRotation`, applied to the model root by `PlaneVisuals`). A correction of 25 m or more snaps. The fade is linear, not exponential, so at 25 fps each frame shows about 15% of a correction instead of most of it in the first frame.
  - **Other clients:** draw the plane 100 ms behind the newest snapshot, blended between the two either side (`SnapshotBuffer`). Their clock eases toward that target instead of jumping (`RenderClock`).
- **Guns and damage** (built 2026-10-29):
  - **Only the server deals damage.** On a client, `PlaneHealth.ApplyDamage` and `HealFraction` do nothing for a Predicted or Interpolated plane.
  - **Part HP rides in every snapshot:** one byte per part, its share of max HP in 255ths, rounded up so only a part at 0 reads as lost (`PackedHealth`, 6 bytes). The client sets each part to it (`PlaneHealth.ApplyServerHealth`): a lost part breaks off, the handling and the body state follow, and `Damaged` / `PartDestroyed` fire as if the hit had happened there. The owner takes it before replaying its inputs, so the replay flies with the server's parts. Healed and reattached parts come back the same way.
  - **Guns run on the server** from the fire button in the owner's inputs, with the usual heat, overheat and Critical-body jams. Each snapshot carries the guns' state (`PackedGuns`: heat, firing, overheated, jammed; 2 bytes).
  - **Client bullets are only for show.** The owner fires at once from its own input; someone else's plane fires while the server says it is firing. Their bullets stop at what they hit but damage nothing, and spark only off the ground. The owner's heat follows its own input; it takes the server's jams and overheats as they start, and its heat only if it drifts by more than 0.1.
  - **Each server hit is sent to the clients** (`GunHit`, unreliable: the target, the part, the point in the target's own space, the damage). Every client sparks it where it draws the target; the shooter's `PlaneGuns.HitPlane` fires from it, so hit markers count only real hits.
  - **Lag compensation** (built 2026-10-29): the server tests a client's bullets against the other planes where that pilot saw them, not where they are now.
    - Each input packet carries the server time the client was drawing the other planes at when it made its newest input (`InputPacket.ViewTime`, 8 bytes; 0 while there's nobody to draw). The server keeps them by input (`ViewTimeLog`); for an input whose packet was lost, it takes the next report a step earlier per input.
    - When the server flies an input, the rewind is now minus that input's view time (`LagCompensation.RewindFor`): the round trip, the server's input buffer and the 100 ms interpolation delay together. It's capped at **0.4 s**, so a pilot with a worse connection than that has to lead a little more, and nobody gets hit by someone shooting at where they were half a second ago.
    - The server keeps the last 0.6 s of every plane's pose, one per step (a `SnapshotBuffer`, cleared on respawn). For each bullet segment, every plane whose rewound pose is within reach of it (12 m plus the bullet radius) gets the segment moved with it from there to where its hitboxes are now (`HitRewind.Map`), and cast against those hitboxes only. The ordinary cast skips those planes, so a bullet can't hit a plane in both places. Terrain, buildings and anything not networked are tested as they are.
    - The hit lands on the hitboxes as they are now, so the damage point, the spark and the `GunHit` all agree. Its local point is taken against the hitboxes' pose (`PlaneController.HitboxPose`: the rigidbody's, a step behind the simulation within a step), which also fixes sparks that were drawn a step's flight (2–4 m) behind the hit.
    - The shooter's own plane isn't rewound: the server fires from its own copy of it, which the client's prediction matches. A host's own plane sees everyone as they are, so it doesn't rewind.
    - The cost falls on the target: a plane can be hit up to the rewind after it ducks behind cover, from the shooter's point of view. Standard for shooters; the cap keeps it short.
    - Measured (local test, rewind ~200 ms): a round's mean miss was 19.5 m on the shooter's screen, 19.3 m against the rewound target on the server, and 34.0 m against where the target really was. So without the rewind, a shot dead on at what you see misses by 15 m.
    - Guns and rockets (built 2026-10-30; the casts are shared, `HitRewind.CastRewound`). Homing missiles chase the target's real position, so they aren't rewound; bombs are for the ground. A rocket's splash is tested against planes as they are.
- **Rockets, missiles and bombs** (built 2026-10-30; `IOrdnance` on `PlaneRockets`, `PlaneMissiles`, `PlaneBombs`):
  - **The server's are the real thing.** Each weapon numbers its launches from 1 and never reuses a number. Every launch (origin, velocity, a missile's target), blast (point, surface, and the plane it hit or the nearest in its splash) and missile loss goes to the clients as a reliable `OrdnanceMessage` (`Net/PackedCombat.cs`), stamped with the server time of the snapshot that first shows it. A blast at a plane also carries the point in that plane's own space, so each client draws it beside the plane as drawn there.
  - **Each snapshot carries the ammo and the missile lock** (`PackedOrdnance`: 3 bytes of ammo, then the lock's progress and, while there's a lock, the target's network id).
  - **Someone else's plane** fires nothing itself. Its launches and blasts wait in a `TimedQueue` until its render clock reaches their time, so a rocket leaves the rail of the plane as drawn, flown on by however late it's shown. Its projectiles hit nothing here and fly until the server's blast (or quietly run out half a second after their lifetime).
  - **Our own rockets and bombs fire at once from our own input**, and blast where they hit here, damaging nothing; the server's launches and blasts of them are ignored. Their ammo follows our prediction: each input's predicted ammo is kept with it (`InputHistory`), and if the server's after the same input differs, ours and every pending prediction move by the difference.
  - **Missiles are the server's to lock and launch.** A client's lock (ours and everyone's, so missile warnings work) comes from the snapshots; pressing fire sends the input and the missile appears when the server's launch comes back, flown on by our input delay. Ours still bursts here on contact or passing close to the target as drawn (the server's blast of it is then not shown again); a missile loses its target only on the server's word.
  - Each server hit by any weapon goes out as a `WeaponHit` (which weapon, target, part, point, damage): a spark for a bullet, and the shooter's hit marker.
  - Not yet: rewinding the lock check and rocket splash; ground targets (AA, towers) take damage only on the server and aren't synced.
- **Abilities** (built 2026-10-30):
  - **The ability's state is part of the flight state:** whether it's running, the seconds left of the effect (or of the cooldown when it isn't), and whether the button is still held from the last press (`PlaneState.AbilityActive` / `AbilityTimeLeft` / `AbilityLatched`; `PlaneAbility.CaptureState` / `RestoreState`). `Replay` steps it after the flight, like the landing gear, so a correction replays a press too, and a prediction that disagrees about whether it's running is corrected.
  - **The server runs it** from the ability button in the owner's inputs. **The owner predicts it** at once, so the afterburner's speed or the roll come without a round trip; a correction puts it right quietly (no second `Activated` / `Ended`). **Someone else's plane** ignores its input: its flame, shield or aura show what the snapshots say.
  - **Only the server's has effects beyond the flight.** The repair aura heals there (the HP comes in the snapshots), the armor shield cuts damage there, and Barrel Roll breaks locks and shakes off missiles there (`BreakLocksOn` only on an Authority plane; the lost missiles reach the clients as `OrdnanceMessage`s). An effect put back by a restore skips its one-off actions (`AbilityStats.Resume`).
  - The effects hang from an `Ability Effects` holder drawn with the model's correction offset, so they don't slide off the plane while a correction glides.
- **The match, bots and AA** (built 2026-10-30 for Teams; the other modes below):
  - **Flow** (`NetMatch`, `NetMatchClock`): the server waits until a player is in, then goes round and round: **warmup** (15 s: everyone flies, nothing scores) → **play** (the Teams card's 5 min; at its start every plane is put back over its home field, fresh) → **scoreboard** (10 s, still flying) → warmup again. When the last player leaves it waits again and its bots leave. There is no frozen countdown: a server can't stop time for some planes and not others, and putting everyone back at the start does the same job.
  - **Teams:** a player joins the team with fewer players. Every peer spawns the Teams pieces (home airfields, their AA, lanes) from the map's layout itself when the map loads (`ModePieceBuilder`), so they need no network objects. Planes join and respawn in the air over their field (the offline rules: `Airfield.FreeAirSlot`), and play opens with every plane parked in its home's takeoff file, rolling at once (`NetSession.LineUpForTakeoff`).
  - **Bots are the server's own network planes** (`NetworkPlane.IsBot`, `NetSession.SpawnBot`): the server flies them with the usual `BotBrain` and every client draws them like anyone else's plane. Each team is filled to 8 (`-teamSize`) with the class it's most short of (`TeamFill`, 3/2/2/1); a bot patrols two of the layout's fight areas by its slot (`TeamFill.PatrolRoute`). When a player takes a place, a bot leaves once it's down (at once outside play). The bots see everyone as they are, so they don't rewind.
  - **Scoring** is the offline Teams rules (`TeamsMode`, `MatchScore`) on the server's deaths: kill credit and assists come from the server's damage record, AA kills go to the gun's team. Each kill in play goes to the clients as a `KillNotice` (victim, killer or AA team, cause, assisters), and the whole match as a `MatchState` (phase, seconds left, team scores, winner, every pilot's kills / assists / deaths / points) on every change and once a second; both are reliable named messages, about 30 bytes a pilot. Every peer reads them through a `NetMatchView` (the server too), which runs the clock on between states and keeps the last 5 kills for the feed. Pilots are their plane's network object id; names ride in the state.
  - **AA guns are the server's** (`NetAirDefense`). Both sides sort the guns by place, so gun *n* is the same gun everywhere. 10 times a second the server sends each gun's aim (`PackedAim`, 4 bytes) and a firing bit (`AirDefenseState`, unreliable); each shell that hits a plane goes out as an `AirDefenseHit` (gun, plane, point in the plane's own space). On a client every gun is `AAGun.ServerDriven`: it swings to the server's aim at twice its traverse rate, fires for show while the server's fires, and bursts on a plane only where the server's shell did, beside the plane as drawn.
  - The NetTest panel shows the clock, the score and the kill feed (the scoreboard at the end); the logs carry `[Net] match:`, `[Net] kill:` and `[Net] scoreboard:` lines on every peer, to compare. Server options `-teamSize N` (0: no bots), `-warmup S`, `-matchLength S`.
- **The modes** (built 2026-10-30; Teams, Capture the Banner, Airfield Domination and Ram Royale):
  - **The server picks the mode** (`-mode Banner`, `Domination`, `RamRoyale`; Teams by default) and names it with the map. Every peer makes its own copy of the mode's rules from the card (`NetSession.GameMode`), builds that mode's pieces from the map's layout (stands, capture fields with their tower and light AA, airfields) and applies its arena if the map has one (Ram Royale's play area, hard edge and closed airfields). A free-for-all colours each pilot its own.
  - **Spawning:** every peer applies the mode's limits to each plane as it spawns or respawns (`MatchMode.OnSpawned`: Ram Royale's weapons off, abilities off, ram damage on), so the owner's prediction and the HUD agree with the server. In an air-start arena planes start on its ring, spread from the others; everyone comes back at the nearest field its team holds to where it went down (home, or a Domination capture; no respawn-point choice online yet). A plane spawned on the ground is spawned parked on clients too (`FollowLife`), so its gear starts down.
  - **The server runs any mode's rules** (`NetMatch`): two sides, or in a free-for-all one per pilot (a player joins the first side with nobody on it; `-teamSize N` there is the number of pilots, bots filling the rest, classes mixed across the field). Kills and rams score by the mode; pilots are scored as their `PlaneController`, as offline, so the modes' own events credit the same pilot. The `MatchState` now carries the mode's headline (`MatchMode.ResultLine`), whether it's a free-for-all, and each pilot's captures, rams, place and whether it's out, in the mode's scoreboard order.
  - **Lives** (Ram Royale's one): a plane out of lives in play stays down (`NetMatch.CanRespawn`) until the next warmup puts everyone back. Its pilot spectates: the chase camera follows the nearest plane still flying, and the next when that one goes down.
  - **Rams** happen only on the server (a client's plane never decides a collision). Each goes to the clients as a `RamNotice` (hitter, victim, damage each way, closing speed), for the ram flash and the logs; the damage comes in the snapshots and the count on the scoreboard. A kill credited after a ram reads "rammed down", a crash with someone's damage on it "forced ... down".
  - **The modes' worlds run on the server in play**, as offline (`NetMatch.Modes.cs`): `BannerWorld` (stands, towed banners, the carrier's drag, captures) and `DominationWorld` (capture fields, their defenses, the handover), fed with the server's planes. They're made fresh at the start of play and put back as built at the next warmup.
  - **Banners go out as a `BannerSync`** (reliable, on every banner event and once a second): each banner's state, carrier, drop point, return timer and captures, plus the events since the last sync. A client keeps its own `BannerWorld`, never ticked: its board is set from the server's (`BannerBoard.SetServer`) and the events are played into it (`BannerWorld.ApplyServer`: the cloth, callouts; then each cloth is put where the board says, for a client that missed an event).
  - **The carrier's drag rides in the snapshot** (`PlaneSnapshot.CarryingBanner`): the owner applies it before replaying, so its prediction flies with the drag from the server's grab. Measured: towing, the runner was capped near 230 km/h (306 without) and its corrections stayed at the usual rate.
  - **Capture fields go out as a `FieldSync`** (reliable, 4 times a second, and at once on a capture): each field's owner, the team capturing it and how far, contested, and its tower's and light AA guns' HP (255ths, rounded up so only a wreck reads 0), who holds every field and for how long, and the captures since the last sync. A client's `DominationWorld` takes it (`SetServerField`, `ApplyServerCapture`): owners hand over (`Airfield.SetTeam`), towers and guns wreck and rebuild on the server's word (`GroundTarget.ServerDriven`, `SetServerHealth`), and the hold-every-field clock follows.
  - **Bots read the same worlds** (`BannerWorld.Active`, `DominationWorld.Active`), on the server for its bots and on a client for a test pilot flown by the bot brain (`-bot`); bots get their mode role by slot (runner / defender / escort, capturer / cover).
  - **Fixed on the way:** `GroundTarget.DistanceTo` used `Collider.ClosestPoint`, which hands the point straight back for a concave mesh collider (the airfield pack's control tower), so every rocket or bomb blast anywhere on the map hit every tower at full damage. It now uses the collider's bounds for those. This was offline too.
  - **Measured** (local tests, Island v2, headless server + 2 clients): Banner (a `-run` runner): grab, drop when shot down, timed return, re-grab and a capture (300, CAP 1) identical on all three logs. Domination (4 a side, bot clients): 3 captures including a recapture, a tower bombed to 3%, wrecked, rebuilt after 45 s and bombed again, the same on the client; a bot-flown client landed and captured a field from its mirrored copy. Ram Royale (8 pilots): the arena, 13 rams on the server and the same 13 on a client, one life, the out pilot watching survivor after survivor, the time-out win on rams, and everyone back for the next round.
- **Session** (`Net/NetSession`, `Scenes/NetTest.unity`, built by `Winging It/Network/Build Net Test Scene`):
  - Scene management is off. The server names the map and the mode when a client connects; the client loads it and answers "ready", and only then gets its plane.
  - The server respawns dead planes after 3 s, over their home field (or as the mode says: its arena's ring, a held field, not at all when out of lives).
  - Start from the connect panel, or from the command line: `-server`, `-host` or `-client [address]`, with `-port`, `-map`, `-autopilot` (test clients fly a set course; `-hunt` chases and shoots the nearest enemy, `-steady` flies an easy level turn, `-ordnance` uses rockets, missiles and bombs too, `-ability` presses the class ability every 7 s, `-run` flies banner runs low through the enemy's stand and then its own, `-bot` lets the bot brain fly it with its slot's mode duty), `-class N` (the class to fly; by default they take turns), `-noLagComp`, `-mode`, `-teamSize`, `-warmup`, `-matchLength` (server), `-quitAfter`, `-screenshot` and `-screenshotAt` (`NetLaunch`).
  - A dedicated server is the normal Windows player run headless: `Planes.exe -batchmode -nographics -server`, or the Linux server build (`PlayerBuilder.BuildLinuxServer`, needs the Linux Dedicated Server module) in the Edgegap container (`Server/`).
  - **A full match turns players away** (connection approval, "Match full"): as many players as the match has planes (8 a side: 16; a free-for-all: its pilots), so bots make way and nobody is over the count.
- **Quick-join** (built 2026-10-30): the game mode screen has an **OFFLINE / ONLINE** toggle (Q / E, LB / RB, or a click; remembered). Online, each card's PLAY is **FIND MATCH**: no map or class screens (the server has the map; the plane is the last one picked), and the card shows FINDING MATCH… with the seconds, CANCEL (Enter / Esc / B), and NO SERVER FOUND / TRY AGAIN if it gives up (60 s). The TIME and BOTS rows give way to "BOTS: FILL EMPTY PLACES" (the server sets both). `Net/QuickJoin` finds the server and `NetLaunch.Join` opens the network scene as its client:
  - **With a matchmaker** (`matchmakerUrl` in `Resources/Online.json`, or `-matchmaker URL -matchmakerToken T`): an Edgegap ticket in the mode's profile (`teams`, `banner`, `domination`, `ramroyale`), polled once a second until a server is assigned; its public IP and the external port of its `gameport` are joined. Cancelling deletes the ticket.
  - **Without** (development, a LAN party, the cross-play test): `Net/LanDiscovery`. The client broadcasts a query on UDP 47777 every second (and sends it straight to `serverAddresses`, 127.0.0.1 by default); every server answers with its mode, map, players / capacity and game port, and the fullest server of that mode with room is joined (players end up together).
  - **In the match** (the NetTest scene, joined from the menu): the real flight HUD, made for the local plane when it spawns (`FlightHUD.CreateFor`, minimap, cluster, markers, warnings), the touch controls on a phone (`TouchControlsUI.Configure`), the match box (clock, score, kill feed) top right, and Esc / Start / ☰ for RESUME or LEAVE MATCH (back to the main menu). A lost or refused connection says why, with BACK TO MENU. The dev stats are on F3.
  - Test option `-quickJoin Mode` starts a quick-join from the main menu at once (with `-autopilot` etc.).
- **Hosted servers** (Edgegap, `Server/README.md`): one container per match group, made by the Edgegap matchmaker from `Server/edgegap-matchmaker.json` (each profile waits up to 10 s to gather 4–16 players, then starts with whoever is queued; bots fill the rest). `Server/deploy-edgegap.ps1` builds the Linux server, packs it (`Dockerfile`, `boot.sh`: `MODE`, `MAP`, `PORT`, `EXIT_WHEN_EMPTY`), pushes it to Edgegap's registry and points one app version per mode at it. **Scale to zero:** a server started with `-exitWhenEmpty S` stops itself after S seconds with nobody on it (counting from the start too, for players who never came); on Edgegap it first asks for its deployment to be stopped (`HostedServer`: `DELETE ARBITRIUM_DELETE_URL` with the one-time token), since Edgegap restarts a process that just exits. Not tried on a live account yet; no backfill yet (a running match keeps its bots rather than taking new players from the matchmaker); no regional beacons yet.
- **Not networked yet:** ejection, and choosing a respawn point (Domination's held fields: the nearest one to where you went down). Network planes fly with every weapon and their ability (or the mode's limits). Online there's no class select (the last class picked offline) and no in-match class change; the scoreboard and the modes' HUD widgets are the match box's text, not the offline screens.
- **Bandwidth:** snapshots are full floats (about 150 bytes per plane, 25 a second), plus about 26 bytes per hit and 40–55 per ordnance launch or blast. With 16 planes (bots included) that is about 60 KB/s down per client; the match state adds about 0.6 KB/s, the AA about 0.4 KB/s, a Banner match about 0.1 KB/s and a Domination match about 0.2 KB/s. Not packed down: the stress test didn't need it.
- **Stress test** (2026-10-30, one PC): a headless server (8 a side, 150 s match) and 16 headless autopilot clients (8 hunters, 4 also firing ordnance and abilities, 4 joining by quick-join), then a 17th, turned away as "Match full". The server held its 60 fps cap all match with 16 players. Input starvation only came from deaths (each respawn's 3 s shows as 150 starved steps); otherwise 1–10 steps per client over 3 minutes. Clients (capped at 30 fps headless): input delay 66–117 ms, about one correction every 10 s, mean 2.6–3.6 m. The match finished normally: 18 kills, 150–170, scoreboard and next warmup.

## Decisions Needed

| Decision | Options | Notes |
|---|---|---|
| ~~Netcode library~~ | **Netcode for GameObjects 2.13.3** (decided 2026-10-29) | Own client prediction on the fixed-step flight model (see Netcode above) |
| ~~Server hosting~~ | **Edgegap** (decided 2026-10-30) | Per-match containers, pay per use, scale to zero (the server stops its own deployment once empty); see `Server/README.md` |
| ~~Matchmaking~~ | **Edgegap's matchmaker** (decided 2026-10-30) | A profile per mode, quick-join; LAN discovery without one |
| ~~Accounts / save / economy~~ | **Unity Gaming Services**: Authentication + Cloud Save (decided 2026-11-04) | Anonymous sign-in first; Cloud Code for the server-side payout later; the coin economy stays our own `PlayerProfile` rather than UGS Economy for now |
| ~~IAP~~ | **Unity IAP** on iOS / Android, **Steam microtransactions** (Steamworks.NET) on PC (decided 2026-11-18) | Server-side receipt validation; see [economy](../01-Game-Design/economy-and-monetization.md#stores-by-platform-decided-2026-11-18) |
| Ads | Unity LevelPlay (rewarded, mobile) | |

## Cost Notes

Dedicated servers cost money while matches are running. For a free-to-play solo project:
- Use **scale-to-zero / on-demand** hosting, so you pay only for active matches.
- Keep the server build lean (headless, no rendering, low tick rate where possible: ~30 Hz).
- For development, run the server locally (or one cheap VM) instead of on paid hosting.

## Recommended Build Order

1. Offline: flight model + per-part damage + repair loop, with bots.
2. Local dedicated server + 2 clients on one PC.
3. Hosted server + matchmaking.
4. Accounts, coins, prize machine.
5. IAP + ads.

## Mobile Considerations

- URP with mobile-friendly quality tiers
- Modest bandwidth: 16 planes × (position, rotation, inputs, part-state bitmask + part HP)
- Aim assist tuned for cross-play fairness

## Open Questions

- [x] Which netcode library? → NGO 2.13.3 (2026-10-29)
- [x] Which hosting provider? → Edgegap (2026-10-30)
- [ ] Server regions at launch? (Edgegap places each match near its players; add latency beacons to the profiles before launch)
- [ ] Account linking (start anonymous, link later to a platform account?)
