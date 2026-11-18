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
| Free gift timer | 75 every 4 hours | Crossy Road-style; decided 2026-11-17, claimed on the PRIZES screen. Doesn't stack; the later claim wins across devices |
| Coin purchase | Store packs | Real money |

**Proposed formula:** `coins = base + floor(score × rate) (+ win bonus)`. Show the breakdown on the post-match screen.

**Built (Phase 9a, 2026-11-03):** `coins = base + floor(score / pointsPerCoin) (+ win bonus)` with provisional rates in `Resources/CoinRates.asset`: base 50, 10 points per coin, win bonus 50 (none for a draw). Paid once at the match end; leaving early pays nothing. Online the client still pays itself from the server's scoreboard into its local save; the server-side grant comes with the cloud save.

### Spending: Skin Shop (Phase 9a)

**Decided (2026-11-04):** skins sell at fixed prices, the cheapest in **about 2 matches** and the dearest in **about 20** at ~100 coins an average match (4 kills, 2 assists, won half the time). Tiers: **200** (Desert, Candy), **400** (Jungle, Checkerboard, Arctic), **700** (Shark, Tiger, Hazard), **1200** (Sunset, Midnight), **2000** (Gilded): ~13,400 coins (~135 matches) for the set. Kept in `Resources/SkinCatalog.asset`; a test holds the 2 / 20 match targets against `CoinRates`.

**First-flight reward:** **Racer** is free and never sold. It is hidden from the shop until the player finishes their first match (offline or online; leaving early doesn't count), which unlocks it (not equipped), and the match-end screen says `NEW SKIN: RACER` next to the coins. Then it shows in the shop as owned (`SkinCatalog.Skin.firstFlightReward`, `GrantFirstFlight`). The shop preview stays on the class picked with ‹ › (no auto-cycling).

### Spending: Prize Machine

- **Decided 2026-11-17:** **150 coins** per spin (about 1.5 matches), against 200 for the cheapest shop item, so spinning is the cheap route and the shop the targeted one.
- Each spin awards **one random cosmetic** from the pool: every priced skin, emblem, trail and blast the player doesn't own yet (free, out-of-the-box and first-flight items are never prizes). The prize is worn at once.
- **Rarity** comes from the item's shop price: Common (up to 300), Rare (450-700), Epic (900+). Odds are 70 / 25 / 5 %, shared out among the tiers that still have something to win; the odds and the count left per tier are shown on the PRIZES screen.
- Fun reveal animation (a crate drops from a plane, parachutes down, and pops open).

**Duplicate rule (decided 2026-11-17):** no-dupe pool. The machine never rolls something the player owns; when they own everything it says ALL COLLECTED and charges nothing.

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

- [x] Spin price: 150 coins (decided 2026-11-17)
- [x] Duplicate rule: no-dupe pool (decided 2026-11-17)
- [ ] PC storefront: Steam, itch, Epic?
- [x] Rarity tiers: Common / Rare / Epic by shop price, 70 / 25 / 5 % (decided 2026-11-17)
- [ ] Does player level still matter? (Proposed: display + a coin bonus on level up)
