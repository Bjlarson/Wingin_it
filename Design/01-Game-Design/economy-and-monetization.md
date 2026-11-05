# Economy & Monetization

Status: Draft
Last updated: 2026-11-04

## Summary

**Free to play (decided).** The only currency is **coins**. Players earn coins at the end of every match (a better score earns more), then spend them on a **random cosmetic prize machine**, like Crossy Road. Revenue comes from **cosmetic sales, coin sales, and rewarded ads that give coins**. Nothing for sale affects gameplay power.

## Goals

- Every match feels rewarding, even a loss.
- Short, simple loop: play → coins → spin → show it off.
- No pay-to-win. All planes of a class are equal for everyone.
- Monetization never interrupts a match.

## Coins

### Earning

| Source | Coins | Notes |
|---|---|---|
| Finish a match | Base amount (TBD) | Always paid, so losing still progresses |
| Match score | Scales with personal score | Kills, assists, objectives, heals |
| Win bonus | TBD | |
| Rewarded ad | TBD (e.g. double the match payout) | Optional, mobile |
| Free gift timer | TBD | Crossy Road-style: free coins every few hours (proposed) |
| Coin purchase | Store packs | Real money |

**Proposed formula:** `coins = base + floor(score × rate) (+ win bonus)`. Show the breakdown on the post-match screen.

**Built (Phase 9a, 2026-11-03):** `coins = base + floor(score / pointsPerCoin) (+ win bonus)` with provisional rates in `Resources/CoinRates.asset`: base 50, 10 points per coin, win bonus 50 (none for a draw). Paid once at the match end; leaving early pays nothing. Online the client still pays itself from the server's scoreboard into its local save; the server-side grant comes with the cloud save.

### Spending: Skin Shop (Phase 9a)

**Decided (2026-11-04):** skins sell at fixed prices, the cheapest in **about 2 matches** and the dearest in **about 20** at ~100 coins an average match (4 kills, 2 assists, won half the time). Tiers: **200** (Desert, Candy), **400** (Jungle, Checkerboard, Arctic), **700** (Shark, Tiger, Hazard), **1200** (Sunset, Midnight), **2000** (Gilded): ~13,400 coins (~135 matches) for the set. Kept in `Resources/SkinCatalog.asset`; a test holds the 2 / 20 match targets against `CoinRates`.

**First-flight reward:** **Racer** is free and never sold. It is hidden from the shop until the player finishes their first match (offline or online; leaving early doesn't count), which unlocks it (not equipped), and the match-end screen says `NEW SKIN: RACER` next to the coins. Then it shows in the shop as owned (`SkinCatalog.Skin.firstFlightReward`, `GrantFirstFlight`). The shop preview stays on the class picked with ‹ › (no auto-cycling).

### Spending: Prize Machine

- Fixed price per spin (TBD, e.g. 100 coins).
- Each spin awards **one random cosmetic** from the pool.
- Fun reveal animation (a crate drops from a plane, parachutes down, and pops open).

**Proposed duplicate rule:** a duplicate converts into a partial coin refund, or the pool only rolls items the player doesn't own yet (Crossy Road style). The second is friendlier and simpler.

## Monetization

| Stream | How | Platforms |
|---|---|---|
| Cosmetic sales | Direct-purchase shop for featured or premium cosmetics (not random) | All |
| Coin sales | Real-money coin packs | All |
| Rewarded ads | Watch an ad for coins (e.g. double the post-match coins) | Mobile; PC has limited ad support, so the PC equivalent is the free gift timer |
| Ads during matches | **None** | — |

**Rules:**
- No forced/interstitial ads during or between matches (proposed). Ads are always opt-in.
- Nothing purchasable affects stats.

## ⚠ Loot Box Regulation

Selling coins that can then be spent on **random** cosmetics makes the prize machine a **loot box** under many rules:

- **Apple and Google** require displaying the **odds** for each item before purchase.
- **Belgium** effectively bans paid loot boxes, and other regions are tightening rules.
- **Age ratings:** PEGI/ESRB add a "In-Game Purchases (Includes Random Items)" label.

Mitigations to plan for:
1. Show drop odds in the prize machine UI.
2. Duplicate protection (no-dupe pool), which makes "you'll get everything eventually" honest.
3. Always offer a **direct-buy** shop alongside the random machine.
4. Region flag to disable buying coins with real money (or the prize machine) where required.
5. Get a quick legal/platform-policy check before launch.

## Technical Needs

- Player accounts + cloud save (coin balance, owned cosmetics), across platforms
- **Server-side** coin grants and purchase validation; the client never decides how many coins it earned
- In-app purchases: Unity IAP (Apple, Google, plus a PC storefront, e.g. Steam)
- Rewarded ads: Unity LevelPlay (mobile)
- See [multiplayer.md](../08-Technical/multiplayer.md)

## Open Questions

- [ ] Spin price and coins per match (target: one spin every ~2–3 matches?)
- [ ] Duplicate rule: no-dupe pool or coin refund?
- [ ] PC storefront: Steam, itch, Epic?
- [ ] Rarity tiers for cosmetics (common / rare / epic)?
- [ ] Does player level still matter? (Proposed: display + a coin bonus on level up)
