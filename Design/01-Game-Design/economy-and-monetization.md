# Economy & Monetization

Status: Draft
Last updated: 2026-11-18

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
| Rewarded ad | The match payout again (match + score + win; level-up coins aren't doubled), once per match | Optional, mobile; a button on the scoreboard (online: under the match box until the next round's play starts). Provisional 2026-11-26, no daily cap yet |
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
| Cosmetic sales | Through coins only: the fixed-price coin shop (not random) and the prize machine. No cosmetic is sold for money directly (decided 2026-11-18) | All |
| Coin sales | Real-money coin packs | All |
| Rewarded ads | Watch an ad for coins (e.g. double the post-match coins) | Mobile; PC has limited ad support, so the PC equivalent is the free gift timer |
| Ads during matches | **None** | — |

**Rules:**
- No forced/interstitial ads during or between matches (proposed). Ads are always opt-in.
- Nothing purchasable affects stats.

## Stores by platform (decided 2026-11-18)

**PC sells on Steam.** Mobile sells through the App Store and Google Play. All three sell the same thing: **coin packs** (consumable). Cosmetics are only ever bought with coins (shop or prize machine), so dollar prices appear only on the COINS screen and coin prices everywhere else (decided 2026-11-18).

One `IStoreBackend` interface hides the platform, like `IProfileStore` / `ICloudProfileBackend` do for saves. The game asks for a product id, the backend runs the platform's checkout, and coins or the item are granted **only after the server has checked the receipt**. In the Editor and in tests a fake backend stands in.

| | iOS | Android | PC (Steam) |
|---|---|---|---|
| Checkout | StoreKit, through **Unity IAP** | Google Play Billing, through **Unity IAP** | **Steam microtransactions** (`ISteamMicroTxn` Web API + the Steam overlay), through **Steamworks.NET**. Unity IAP doesn't support Steam |
| Who starts the purchase | The phone (Unity IAP) | The phone (Unity IAP) | Our server: it calls `InitTxn` with the publisher Web API key, Steam shows the approval in the overlay, the client hears back, the server calls `FinalizeTxn` |
| Receipt check | Server checks the App Store receipt / transaction (UGS Cloud Code) | Server checks the purchase token with the Play Developer API, then acknowledges it (Google refunds anything not acknowledged within 3 days) | Built in: the server finalised the transaction itself |
| Restoring purchases | Not needed: coin packs are consumables, which Apple doesn't restore; coins and cosmetics come back through the cloud save | Same | Same |
| Account | Anonymous UGS sign-in, linked to **Game Center** for cross-device | Anonymous UGS sign-in, linked to **Google Play Games** | Anonymous UGS sign-in, linked to the **Steam** account (session ticket) |
| Rewarded ads ("double coins") | **LevelPlay**, reward confirmed server-to-server | **LevelPlay**, same | None. The free gift timer is the PC's free coins |
| Ad consent | Apple ATT prompt + GDPR consent | GDPR consent (Google UMP) | — |
| Store cut | 15% (Small Business Program, under $1M/yr), else 30% | 15% on the first $1M/yr | 30% (lower above $10M) |
| Sign-up | Apple Developer, $99 / year | Google Play Console, $25 once | Steamworks, $100 per app (recouped after $1,000 sales) |
| Testing purchases | Sandbox testers / TestFlight | Internal testing track + license testers | Steam's sandbox microtransaction API on our own app id |

**Rules every store shares:**
- Prices are set in each store's console (they handle local currency and tax), not in the game. The game shows the price string the store returns.
- The prize machine odds are on the PRIZES screen already (Apple and Google require it for paid randomised items; Steam doesn't, but the same screen ships there).
- A region flag can switch off coin packs where paid loot boxes are not allowed (Belgium); nothing is sold for money there, and everything can still be earned in play.
- Age rating: "In-Game Purchases (Includes Random Items)" on PEGI / ESRB / IARC (Google uses IARC; Steam asks the same questions).

**Coin packs (decided 2026-11-18, the "gentle ladder"):** $0.99 = 300 · $4.99 = 1,800 (+19%) · $9.99 = 4,000 (+32%) · $19.99 = 9,000 (+49%). The small pack is two spins; the bonus is measured against the small pack's rate. Product ids `coins_300` … `coins_9000`.

**Direct buy for money: no (decided 2026-11-18).** Briefly built and dropped the same day: the shop shows coin prices only, and money only buys coins. The coin shop's fixed prices are the non-random alternative to the prize machine.

**Built 2026-11-18 (store-independent half):** `Profile/StoreProducts` (the packs above), `Profile/Purchases` (`IStoreBackend`, `PurchaseReceipt`, `Apply` grants a validated receipt once per transaction id, kept in `ProfileData.grantedPurchases` and cloud-merged; `CoinPacksAllowed` blocks packs in Belgium; `Region` from `-region XX` or the device), `FakeStoreBackend` (Editor and development builds only; release builds have no store until the real backends land). The hangar's fourth section **COINS** lists the packs with bonus and store price: a press picks one, a gold CONFIRM row under them buys it.

## ⚠ Loot Box Regulation

Selling coins that can then be spent on **random** cosmetics makes the prize machine a **loot box** under many rules:

- **Apple and Google** require displaying the **odds** for each item before purchase.
- **Belgium** effectively bans paid loot boxes, and other regions are tightening rules.
- **Age ratings:** PEGI/ESRB add a "In-Game Purchases (Includes Random Items)" label.

Mitigations to plan for:
1. Show drop odds in the prize machine UI.
2. Duplicate protection (no-dupe pool), which makes "you'll get everything eventually" honest.
3. Always offer a **direct-buy** shop alongside the random machine (the fixed-price coin shop).
4. Region flag to disable buying coins with real money (or the prize machine) where required.
5. Get a quick legal/platform-policy check before launch.

## Technical Needs

- Player accounts + cloud save (coin balance, owned cosmetics), across platforms
- **Server-side** coin grants and purchase validation; the client never decides how many coins it earned
- In-app purchases: Unity IAP on mobile (Apple, Google), Steam on PC; see [Stores by platform](#stores-by-platform-decided-2026-11-18)
- Rewarded ads: Unity LevelPlay (mobile)
- See [multiplayer.md](../08-Technical/multiplayer.md)

## Open Questions

- [x] Spin price: 150 coins (decided 2026-11-17)
- [x] Duplicate rule: no-dupe pool (decided 2026-11-17)
- [x] PC storefront: **Steam** (decided 2026-11-18)
- [x] Rarity tiers: Common / Rare / Epic by shop price, 70 / 25 / 5 % (decided 2026-11-17)
- [ ] Does player level still matter? (Proposed: display + a coin bonus on level up)
