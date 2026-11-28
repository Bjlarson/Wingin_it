# Progression

Status: Draft
Last updated: 2026-10-13

## Summary

**Players level up, not planes (decided).** Every plane of a class is equally powerful for everyone, so matches come down to skill. Players earn XP from matches, which raises a persistent **player level** that unlocks **cosmetics**. Cosmetics are how players show progress and set themselves apart.

> This replaces the earlier in-match plane-tier model (Trainer → Mk II → Elite). Earlier we said "nothing carries over between matches." That still holds for **power**: no stats, weapons, or abilities carry over. Cosmetics and player level are the only things that persist.

## Goals

- Skill decides fights, not time played or levels.
- A new player in their first match has the same plane as a veteran.
- Players always have something to show off and something to work toward.
- Cosmetics are visible to others in the air: paint, trails, explosions.

## Non-Goals

- In-match plane upgrades or stat tiers
- Persistent stat boosts, weapon unlocks, or pay-to-win items
- A .io-style "start weak, grow big" curve

## In-Match

- Pick any class at spawn. **Decided:** you can switch class on respawn, or parked at a home airfield once repaired (see [aircraft-classes](../02-Mechanics/aircraft-classes.md#class-selection)).
- Every class has its full loadout and ability from spawn (see [aircraft-classes.md](../02-Mechanics/aircraft-classes.md)).
- Kills, assists, and objectives earn **team score** (to win the match) and **personal XP** (for player level). Team score values: kill 50, assist 20, objectives set per objective (see [match-modes](match-modes.md#team-score-built-2026-10-17)); a pilot's own share is their **personal score**.
- **Death penalty:** the respawn timer, the flight time back to the fight, and score for the enemy. Nothing else. Retreating to repair is still the smart move, because dying wastes a big chunk of a 5-minute match.

## Player XP Sources (decided 2026-11-04)

A finished match gives **XP = 100 (finishing) + personal score (1 XP per point) + 100 (win)**, the same shape as the coin payout. Personal score already counts kills, assists and objectives, so XP follows it without separate tracking. Rates live in `Resources/LevelRates` (`Profile/LevelRates`).

| Source | XP | Notes |
|---|---|---|
| Kill | 50 | Through personal score |
| Assist | 20 | Through personal score |
| Objectives (convoy, supply drop, capture) | Their score value | Through personal score |
| Successful repair landing | 0 for now | Could score points later, to teach the core mechanic |
| Heal teammates (Support) | 0 for now | Scores points later, so Support players level too |
| Match win | 100 | None for a draw |
| Match completion | 100 | So losing still progresses |

## Player Level

- Persistent across matches and platforms (cross-play, so the account should follow the player). Saved as total XP in the profile record; the cloud merge keeps the higher XP, so a level is never lost.
- **Curve (decided 2026-11-04):** level n → n+1 costs 600 + 100·(n − 1) XP, **no cap**. With an average match (~390 XP) that's level 2 in ~2 matches, level 10 in ~23, level 30 in ~150. Prestige or seasons can come later.
- **Level-up reward (2026-11-04):** 100 coins per level gained. A free prize-machine spin can replace it once the machine exists.
- Shown on the main menu next to the coins and on the match-end screen (LEVEL UP and an XP bar). **Still to do:** show it next to every pilot's name in the scoreboard and kill feed, which needs the level synced online like the skin id.

## Earning Cosmetics (decided)

Players earn **coins** at the end of each match (more for a better score) and spend them on a **random cosmetic prize machine**, Crossy Road style. Cosmetics can also be bought directly. See [economy-and-monetization.md](economy-and-monetization.md).

## Cosmetics

| Category | Examples | Visible to others? |
|---|---|---|
| Plane skins / paint jobs | Camo, chrome, candy stripes, shark mouth | Yes |
| Decals / nose art | Emblems, numbers, cartoon mascots | Yes |
| Smoke trail color | Rainbow, team-tinted, sparkle | Yes |
| Destruction effect | Confetti explosion, cartoon "POOF" | Yes |
| Pilot avatar / helmet | Shown in kill feed and scoreboard | Yes |
| Titles / badges | "Ace", "Mechanic", "Untouchable" | Yes |
| Kill banner / calling card | Shown to the victim | Yes |

**Readability rule:** cosmetics must never hide team color, class silhouette, or damage smoke. Team color stays on a fixed area (e.g. wingtips + tail), and damage smoke overrides custom trails. See [art-direction.md](../03-Art/art-direction.md).

### Smoke trails (decided 2026-11-04)

- **What it is:** one thick, fading ribbon of coloured smoke from the tail (airshow style), ~2 s long (~180 m at cruise), widening as it goes.
- **When it shows:** only while the plane is in the air and **Healthy** with its engine running. It stops on the ground and the moment the plane is Damaged, Critical or has lost its engine, so damage smoke always takes over; it starts again after a respawn (or a repair back to Healthy).
- **No dull colours:** every trail colour must be saturated (catalog check). White, grey and black are reserved for damage smoke.
- **Sold** in the shop at fixed prices, on a TRAILS tab beside SKINS, bought once (trails don't depend on the class). The out-of-the-box choice is **No Trail**. Spins come later with the prize machine.
- **Launch set and provisional prices:** No Trail (default), Team Colors (free, painted in the plane's team colour), Bubblegum 300, Lime 300, Ocean 400, Afterburner 700, Sunset 700, Rainbow 1500. The "sparkle" idea is left for later (it needs a particle effect, not just colours).
- **Bots** fly no trail.

### Destruction effects (decided 2026-11-05)

- **What it is:** the blast a plane goes down in when it's **shot down in mid-air** (shot, rammed or out of bounds). It replaces the usual fireball, and **everyone sees it**. Crashes into the ground keep their dust and dirt, ditching keeps its splash, so the ground still reads.
- **The kill still reads:** every blast is as big as the usual one, with a flash and usually a comic word, and the wreck still breaks up and falls out of it trailing smoke and fire.
- **Sold** in the shop at fixed prices, on a BLASTS tab beside SKINS and TRAILS, bought once (not per class). The out-of-the-box choice is **Classic** (the usual BOOM!). The shop previews the highlighted blast going off over the hangar plane every 3 s.
- **Launch set and provisional prices:** Classic (default), Team Colors (free: the usual blast with its fireball and shock ring in the team colour), Poof 400 (a pastel cartoon cloud, sparkles, "POOF!", no fire), Confetti 600 (a shower of paper confetti, a pastel puff, "POP!"), Fireworks 1200 (three shells of coloured stars bursting one after another, then glitter). **2026-11-26:** the default (id `classic`, shown as Cartoon) is now a fire-free cartoon burst of ink-outlined white clouds, little stars and a random comic word (BOOM!, POP!, POW!, BANG!); Team Colors is that burst in the team colour. Added: Fireball (free, the old fiery default), Pillow Fight 500 (feathers, "FWUMP!"), Kapow 700 (hot comic clouds, action lines, "KAPOW!"), Zap 800 (lightning bolts, sparks, "ZAP!").
- **Bots** blow up the classic way.

### Nose art (decided 2026-11-05)

- **What it is:** one emblem, painted on **both sides of the nose** (where each class has a clear patch of fuselage, off the wing root, canopy and exhausts), facing forward on each side. **Everyone sees it.** One equip slot, like trails and blasts. Numbers and wing roundels are not part of it.
- **Over any skin, in its own colours:** flat cartoon colours with an ink outline, never team-tinted, and kept off the team zone (wingtips, tail), so the readability rules hold. It rides the fuselage, so it breaks off with it as debris.
- **Sold** in the shop at fixed prices, on a DECALS tab beside SKINS, bought once (not per class). The out-of-the-box choice is **No Emblem**; the shop shows the highlighted emblem on the hangar plane.
- **Launch set and provisional prices:** No Emblem (default), Lucky Star (free), Jolly Roger 300, Lightning 300, Cartoon Bomb 400, Ace of Spades 700, Winged Heart 700, Crown 1200.
- **Bots** wear none.

## Challenges (idea, post-prototype)

Cosmetics can also come from challenges ("Land with under 5% HP", "Shoot down a plane while it's landing", "10 Barrel Roll missile dodges"). These reward the signature mechanics and give players goals beyond leveling.

## Technical Implications

Persistent player level and cosmetics need **player accounts and cloud save** (e.g. Unity Authentication + Cloud Save). See [multiplayer.md](../08-Technical/multiplayer.md).

## Open Questions

- [x] Is there a level cap, or prestige/seasons? No cap for now (2026-11-04); prestige/seasons later, if at all
- [x] Unlock style: coins → random prize machine (+ direct-buy shop)
- [x] Monetization: free to play, cosmetic + coin sales, rewarded ads
- [ ] Does player level do anything beyond display + bonus coins?
- [x] Class switching: on respawn, or repaired at a home airfield (decided 2026-10-17)
