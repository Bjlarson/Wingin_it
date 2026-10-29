# Multiplayer (Technical Notes)

Status: Draft
Last updated: 2026-10-29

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
  - **Other clients:** draw the plane 100 ms behind the newest snapshot, blended between the two either side (`SnapshotBuffer`). Their clock eases toward that target instead of jumping (`RenderClock`).
- **Session** (`Net/NetSession`, `Scenes/NetTest.unity`, built by `Winging It/Network/Build Net Test Scene`):
  - Scene management is off. The server names the map when a client connects; the client loads it and answers "ready", and only then gets its plane.
  - The server respawns dead planes after 3 s, on their team's side of the map.
  - Start from the connect panel, or from the command line: `-server`, `-host` or `-client [address]`, with `-port`, `-map`, `-autopilot` (test clients fly a set course), `-quitAfter`, `-screenshot` and `-screenshotAt` (`NetLaunch`).
  - A dedicated server is the normal Windows player run headless: `Planes.exe -batchmode -nographics -server`.
- **Not networked yet:** weapons, abilities, ejection, damage and part state, bots, AA, the match and modes. Network planes fly without weapons and abilities, and a client never sees damage. The main menu's match is untouched.
- **Bandwidth:** snapshots are full floats (about 130 bytes per plane, 25 a second). With 16 planes that is about 50 KB/s down per client. Packing it down (half floats, deltas) is for the stress test.

## Decisions Needed

| Decision | Options | Notes |
|---|---|---|
| ~~Netcode library~~ | **Netcode for GameObjects 2.13.3** (decided 2026-10-29) | Own client prediction on the fixed-step flight model (see Netcode above) |
| Server hosting | Edgegap, AWS GameLift, PlayFab Multiplayer Servers, Unity's hosting partners | Check current offerings and pricing at decision time |
| Matchmaking | Unity Matchmaker, the hosting provider's own matchmaker | Quick-join into 8v8 |
| Accounts / save / economy | Unity Authentication + Cloud Save + Economy, or PlayFab | Must work cross-platform |
| IAP | Unity IAP (App Store, Google Play, PC store) | Server-side receipt validation |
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
- [ ] Which hosting provider?
- [ ] Server regions at launch?
- [ ] Account linking (start anonymous, link later to a platform account?)
