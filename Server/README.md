# Dedicated server hosting (Edgegap)

Decided 2026-10-30: the dedicated servers run on **Edgegap**. Each match is its own container, started by the Edgegap matchmaker when players queue, and it stops its own deployment once it has been empty for two minutes, so nothing is paid while nobody plays. See [multiplayer](../Design/08-Technical/multiplayer.md).

| File | What it is |
|---|---|
| `Dockerfile` | Ubuntu 22.04 + the Linux server build (`Builds/LinuxServer`, from `PlayerBuilder.BuildLinuxServer`), run as a non-root user |
| `boot.sh` | Starts the server from the app version's environment: `MODE`, `MAP`, `PORT`, `EXIT_WHEN_EMPTY` |
| `edgegap-matchmaker.json` | One matchmaker profile per game mode (`teams`, `banner`, `domination`, `ramroyale`). Each waits up to 10 s to gather 4–16 players, then starts with whoever is queued; the server's bots fill the rest |
| `deploy-edgegap.ps1` | Build → `docker build` → push to `registry.edgegap.com` → create or update the four app versions (`MODE` = the mode) |

## One-time setup (you)

1. Make an Edgegap account and an application named `winging-it`.
2. Install Docker Desktop.
3. Set `EDGEGAP_API_TOKEN`, `EDGEGAP_REGISTRY_PROJECT`, `EDGEGAP_REGISTRY_USER`, `EDGEGAP_REGISTRY_TOKEN`.
4. Run `.\Server\deploy-edgegap.ps1 -Tag <date>` with the Unity Editor closed.
5. In the dashboard, create a matchmaker from `edgegap-matchmaker.json` and start it.
6. Put its API URL and client token in `Assets/_Project/Resources/Online.json` (`matchmakerUrl`, `matchmakerToken`), or pass `-matchmaker URL -matchmakerToken T` to a client.

With no `matchmakerUrl`, FIND MATCH searches the local network instead (any `-server` on the LAN answers on UDP 47777).

## Not done yet

- Untested against a live Edgegap account: the app version fields, the self-stop call (`DELETE ARBITRIUM_DELETE_URL`) and the ticket JSON come from Edgegap's docs.
- Backfill: a running match doesn't take new players from the matchmaker yet. Each group gets a fresh server, and a match's empty places stay bots.
- Regions: no latency beacons in the profiles yet, so Edgegap places the server near the players' IPs.
