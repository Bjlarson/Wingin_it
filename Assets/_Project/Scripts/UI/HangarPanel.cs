using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Profile;
using static WingingIt.UI.GlassGUI;

namespace WingingIt.UI
{
    /// <summary>
    /// The HANGAR screen off the main menu (Design/06-UI-UX/front-end-menus.md#hangar-decided-2026-11-05), in two
    /// sections picked in its header. <b>LOADOUT</b> (where it opens) is the garage: a SKIN / NOSE ART / TRAIL / BLAST tab
    /// row that names what's worn in each slot, and a tile per thing the player owns (<see cref="Locker"/>), one press to
    /// equip, plus a last SHOP tile that jumps to the same tab in the shop. <b>SHOP</b> is the Phase 9a buy grid: every
    /// skin, emblem, trail or blast with its swatch and price (or OWNED / EQUIPPED), pressed through
    /// <see cref="Shop.Press"/> (or <see cref="Shop.PressDecal"/>, <see cref="Shop.PressTrail"/>,
    /// <see cref="Shop.PressExplosion"/>): equip, or arm then buy and wear. The prize machine joins as a third section.
    /// Both share a ‹ class › row; the hangar plane shows the highlighted skin or emblem, the highlighted trail as a still
    /// ribbon, or the highlighted blast going off over it, in the chosen class (the caller drives that from
    /// <see cref="ClassIndex"/>, <see cref="OnDecals"/>, <see cref="OnTrails"/>, <see cref="OnExplosions"/> and the
    /// Focused* ids). Keyboard / gamepad: Up from the top row of tiles reaches the tabs, Up again the sections; Left /
    /// Right there switch them. Call <see cref="HandleInput"/> from Update and <see cref="Draw"/> from OnGUI.
    /// </summary>
    public sealed class HangarPanel
    {
        const float PanelW = 720f, ShopTabRowH = 56f, LoadoutTabRowH = 76f, ClassRowH = 64f, MaxTileH = 156f, Gap = 16f;
        const float TileTextH = 70f; // a tile's name and status lines under its swatch
        const int Columns = 3;
        const int TabRowFocus = -1, SectionRowFocus = -2, ConfirmFocus = -3;
        const float ConfirmH = 56f; // the shop's CONFIRM button under the grid

        public enum Section { Loadout, Shop, Prizes, Coins }
        static readonly string[] SectionNames = { "LOADOUT", "SHOP", "PRIZES", "COINS" };
        static readonly string[] ShopTabNames = { "SKINS", "DECALS", "TRAILS", "BLASTS" };
        static readonly string[] LoadoutTabNames = { "SKIN", "NOSE ART", "TRAIL", "BLAST" };

        readonly GlassGUI _g;
        int _focus; // the highlighted tile; -1 is the tab row, -2 the section row
        int _class;
        Section _section;
        Locker.Slot _tab;
        string _armed; // the priced skin, emblem, trail or blast picked in the shop, waiting for CONFIRM
        // Prize machine: the last spin's prize is held back until the reel stops.
        Prize _prize;
        float _spunAt = -10f;
        string _prizeNote;
        const float ReelTime = 1.4f;
        readonly System.Random _rng = new();
        // Coin packs: the one picked in COINS (waiting for CONFIRM), the last purchase's note, and whether a checkout is open.
        int _pack = -1;
        string _storeNote;
        bool _buying;

        public HangarPanel(GlassGUI g) => _g = g;

        static PlayerProfile P => PlayerProfile.Current;
        bool InLoadout => _section == Section.Loadout;

        IReadOnlyList<SkinCatalog.Skin> Skins =>
            InLoadout ? Locker.Skins(P, SkinCatalog.Current) : SkinCatalog.Current.ShopSkins(P);
        IReadOnlyList<DecalCatalog.Decal> Decals =>
            InLoadout ? Locker.Decals(P, DecalCatalog.Current) : DecalCatalog.Current.Decals;
        IReadOnlyList<TrailCatalog.Trail> Trails =>
            InLoadout ? Locker.Trails(P, TrailCatalog.Current) : TrailCatalog.Current.Trails;
        IReadOnlyList<ExplosionCatalog.Explosion> Blasts =>
            InLoadout ? Locker.Blasts(P, ExplosionCatalog.Current) : ExplosionCatalog.Current.Explosions;

        /// <summary>The tab's items in this section (the loadout's SHOP tile not counted).</summary>
        int ItemCount => _tab switch
        {
            Locker.Slot.Decal => Decals.Count, Locker.Slot.Trail => Trails.Count, Locker.Slot.Blast => Blasts.Count, _ => Skins.Count,
        };

        /// <summary>Tiles in the grid: the items, and in the loadout the SHOP tile after them.</summary>
        int TileCount => ItemCount + (InLoadout ? 1 : 0);

        /// <summary>The section showing.</summary>
        public Section Showing => _section;

        /// <summary>The class the hangar plane shows the skins and trails on.</summary>
        public int ClassIndex => _class;

        /// <summary>The nose art tab is open: the hangar plane should wear <see cref="FocusedDecal"/>.</summary>
        public bool OnDecals => _tab == Locker.Slot.Decal;

        /// <summary>The trail tab is open: the hangar plane should show <see cref="FocusedTrail"/>.</summary>
        public bool OnTrails => _tab == Locker.Slot.Trail;

        /// <summary>The blast tab is open: the hangar plane should show <see cref="FocusedExplosion"/> going off.</summary>
        public bool OnExplosions => _tab == Locker.Slot.Blast;

        /// <summary>The highlighted skin's id on the skin tab (the hangar plane wears it), else the equipped one.</summary>
        public string FocusedSkin => _tab == Locker.Slot.Skin ? FocusedId(Skins, s => s.id) ?? P.EquippedSkin : P.EquippedSkin;

        /// <summary>The highlighted emblem's id on the nose art tab, else the equipped one.</summary>
        public string FocusedDecal => _tab == Locker.Slot.Decal ? FocusedId(Decals, d => d.id) ?? P.EquippedDecal : P.EquippedDecal;

        /// <summary>The highlighted trail's id on the trail tab, else the equipped one.</summary>
        public string FocusedTrail => _tab == Locker.Slot.Trail ? FocusedId(Trails, t => t.id) ?? P.EquippedTrail : P.EquippedTrail;

        /// <summary>The highlighted blast's id on the blast tab, else the equipped one.</summary>
        public string FocusedExplosion => _tab == Locker.Slot.Blast ? FocusedId(Blasts, b => b.id) ?? P.EquippedExplosion : P.EquippedExplosion;

        /// <summary>The highlighted tile's item id, or null when the focus is on a row or the SHOP tile.</summary>
        string FocusedId<T>(IReadOnlyList<T> list, System.Func<T, string> id) =>
            _section is Section.Prizes or Section.Coins ? null
            : _focus == ConfirmFocus ? (ArmedIndex >= 0 && ArmedIndex < list.Count ? id(list[ArmedIndex]) : null)
            : _focus >= 0 && _focus < list.Count ? id(list[_focus]) : null;

        /// <summary>The tile of the item picked in the shop (waiting for CONFIRM), or -1.</summary>
        int ArmedIndex => _armed == null ? -1 : _tab switch
        {
            Locker.Slot.Decal => IndexOf(Decals, d => d.id == _armed),
            Locker.Slot.Trail => IndexOf(Trails, t => t.id == _armed),
            Locker.Slot.Blast => IndexOf(Blasts, b => b.id == _armed),
            _ => IndexOf(Skins, sk => sk.id == _armed),
        };

        /// <summary>Opens the LOADOUT on the skin tab at the equipped skin, shown on <paramref name="classIndex"/> (the class picked last).</summary>
        public void Open(int classIndex)
        {
            _class = classIndex;
            _section = Section.Loadout;
            ShowTab(Locker.Slot.Skin);
        }

        /// <summary>Switches section on the same tab, on the tile worn now.</summary>
        void ShowSection(Section section)
        {
            _section = section;
            _storeNote = null;
            ShowTab(_tab);
        }

        /// <summary>Switches tab, on the tile worn now.</summary>
        void ShowTab(Locker.Slot tab)
        {
            _tab = tab;
            _armed = null;
            _pack = -1;
            _focus = Mathf.Max(0, tab switch
            {
                Locker.Slot.Decal => IndexOf(Decals, d => d.id == P.EquippedDecal),
                Locker.Slot.Trail => IndexOf(Trails, t => t.id == P.EquippedTrail),
                Locker.Slot.Blast => IndexOf(Blasts, b => b.id == P.EquippedExplosion),
                _ => IndexOf(Skins, s => s.id == P.EquippedSkin),
            });
        }

        /// <summary>The loadout's SHOP tile: the shop on the same tab, on the first thing still to buy.</summary>
        void GoShopping()
        {
            ShowSection(Section.Shop);
            int first = _tab switch
            {
                Locker.Slot.Decal => IndexOf(Decals, d => !P.OwnsDecal(d.id)),
                Locker.Slot.Trail => IndexOf(Trails, t => !P.OwnsTrail(t.id)),
                Locker.Slot.Blast => IndexOf(Blasts, b => !P.OwnsExplosion(b.id)),
                _ => IndexOf(Skins, s => !P.Owns(s.id)),
            };
            if (first >= 0)
                _focus = first;
        }

        static int IndexOf<T>(IReadOnlyList<T> list, System.Func<T, bool> match)
        {
            for (int i = 0; i < list.Count; i++)
                if (match(list[i]))
                    return i;
            return -1;
        }

        /// <summary>
        /// Keyboard / gamepad: arrows move round the grid (Up from its top row reaches the tabs, then the sections),
        /// Q / E (LB / RB) change class. True when the player backs out.
        /// </summary>
        public bool HandleInput(MenuNav nav, int classCount)
        {
            if (nav.Back)
                return true;
            if (nav.PrevTab) _class = MenuMath.Step(_class, -1, classCount);
            if (nav.NextTab) _class = MenuMath.Step(_class, 1, classCount);
            if (_section == Section.Coins && _focus >= 0)
            {
                if (nav.Up)
                    _focus = _focus > 0 ? _focus - 1 : SectionRowFocus;
                else if (nav.Down)
                    _focus = Mathf.Min(_focus + 1, CoinRows - 1);
                else if (nav.Confirm)
                    PressCoinRow(_focus);
                return false;
            }
            if (_section == Section.Prizes && _focus >= 0)
            {
                if (nav.Up)
                    _focus = _focus == 1 ? 0 : SectionRowFocus;
                else if (nav.Down)
                    _focus = 1;
                else if (nav.Confirm)
                {
                    if (_focus == 1) ClaimGift();
                    else Spin();
                }
                return false;
            }
            if (_focus == SectionRowFocus)
            {
                if (nav.Left || nav.Right)
                {
                    ShowSection((Section)MenuMath.Step((int)_section, nav.Left ? -1 : 1, SectionNames.Length));
                    _focus = SectionRowFocus;
                }
                else if (nav.Down || nav.Confirm)
                    _focus = _section is Section.Prizes or Section.Coins ? 0 : TabRowFocus;
                return false;
            }
            if (_focus == TabRowFocus)
            {
                if (nav.Left || nav.Right)
                {
                    ShowTab((Locker.Slot)MenuMath.Step((int)_tab, nav.Left ? -1 : 1, ShopTabNames.Length));
                    _focus = TabRowFocus;
                }
                else if (nav.Up)
                    _focus = SectionRowFocus;
                else if (nav.Down || nav.Confirm)
                    _focus = 0;
                return false;
            }
            if (_focus == ConfirmFocus)
            {
                if (nav.Up)
                    _focus = Mathf.Max(0, ArmedIndex);
                else if (nav.Confirm)
                    ConfirmBuy();
                return false;
            }
            int n = TileCount;
            if (nav.Left) _focus = MenuMath.Step(_focus, -1, n);
            if (nav.Right) _focus = MenuMath.Step(_focus, 1, n);
            if (nav.Up) _focus = _focus - Columns >= 0 ? _focus - Columns : TabRowFocus;
            if (nav.Down && _focus / Columns < (n - 1) / Columns) _focus = Mathf.Min(_focus + Columns, n - 1);
            else if (nav.Down && _section == Section.Shop && _armed != null)
                _focus = ConfirmFocus;
            if (nav.Confirm && _focus >= 0)
            {
                Press(_focus);
                if (_section == Section.Shop && _armed != null)
                    _focus = ConfirmFocus; // picked: the keyboard goes on to CONFIRM
            }
            return false;
        }

        void ClaimGift()
        {
            if (FreeGift.TryClaim(P, System.DateTime.UtcNow))
                _prizeNote = $"FREE GIFT  +{Coins(FreeGift.Coins)} COINS";
        }

        bool Reeling => Time.unscaledTime - _spunAt < ReelTime;

        void Spin()
        {
            if (Reeling)
                return;
            var result = PrizeMachine.Spin(P, PrizeMachine.Pool(P), () => _rng.NextDouble(), out var prize);
            _prizeNote = result switch
            {
                PrizeMachine.SpinResult.TooFewCoins => $"{Coins(PrizeMachine.SpinPrice - P.Coins)} MORE COINS NEEDED",
                PrizeMachine.SpinResult.NothingLeft => "YOU HAVE COLLECTED EVERYTHING",
                _ => null,
            };
            if (prize != null)
            {
                _prize = prize;
                _spunAt = Time.unscaledTime;
            }
        }

        void Press(int index)
        {
            if (index < 0 || index >= TileCount)
                return;
            _focus = index;
            if (index >= ItemCount) // the loadout's SHOP tile
            {
                GoShopping();
                return;
            }
            if (_section == Section.Shop && _armed != null && _armed == ItemId(index))
                return; // already picked: CONFIRM buys it
            PressItem(index);
        }

        string ItemId(int index) => _tab switch
        {
            Locker.Slot.Decal => Decals[index].id,
            Locker.Slot.Trail => Trails[index].id,
            Locker.Slot.Blast => Blasts[index].id,
            _ => Skins[index].id,
        };

        /// <summary>The shop's rules for a press (<see cref="Shop.Press"/>): equip, claim, pick (arm), or buy the picked one.</summary>
        void PressItem(int index)
        {
            switch (_tab)
            {
                case Locker.Slot.Trail:
                    Shop.PressTrail(P, TrailCatalog.Current, Trails[index].id, ref _armed);
                    break;
                case Locker.Slot.Decal:
                    Shop.PressDecal(P, DecalCatalog.Current, Decals[index].id, ref _armed);
                    break;
                case Locker.Slot.Blast:
                    Shop.PressExplosion(P, ExplosionCatalog.Current, Blasts[index].id, ref _armed);
                    break;
                default:
                    Shop.Press(P, SkinCatalog.Current, Skins[index].id, ref _armed);
                    break;
            }
        }

        /// <summary>CONFIRM under the shop grid: buys the picked item and wears it.</summary>
        void ConfirmBuy()
        {
            int i = ArmedIndex;
            if (i < 0)
                return;
            PressItem(i); // the second press on an armed item buys it
            _focus = i;
        }

        /// <summary>Draws the panel. True when the back arrow was clicked.</summary>
        public bool Draw(float width, float height, MenuNav nav, float glow, IReadOnlyList<FlightStats> classes)
        {
            if (_section == Section.Prizes)
                return DrawPrizes(width, height, glow);
            if (_section == Section.Coins)
                return DrawCoinStore(width, height, glow);
            int items = ItemCount, n = TileCount;
            if (_focus == ConfirmFocus && ArmedIndex < 0)
                _focus = 0;
            if (_focus != ConfirmFocus)
                _focus = Mathf.Clamp(_focus, SectionRowFocus, n - 1);
            _class = classes.Count > 0 ? Mathf.Clamp(_class, 0, classes.Count - 1) : 0;
            var stats = classes.Count > 0 ? classes[_class] : null;

            // Tiles shrink (swatch first) when a long grid wouldn't fit the screen.
            float tabRowH = InLoadout ? LoadoutTabRowH : ShopTabRowH;
            float chrome = 96f + tabRowH + ClassRowH + 64f + (_section == Section.Shop ? ConfirmH + Gap : 0f);
            int rows = (n + Columns - 1) / Columns;
            float tileH = Mathf.Clamp((height - 64f - chrome) / Mathf.Max(1, rows) - Gap, TileTextH + 40f, MaxTileH);
            float panelH = chrome + rows * (tileH + Gap);
            var panel = new Rect(Mathf.Max(48f, width * 0.06f), Mathf.Max(32f, (height - panelH) / 2f), PanelW, panelH);
            _g.Panel(panel, glow);
            var backRect = new Rect(panel.x + 20f, panel.y + 22f, 52f, 52f);
            bool hover = backRect.Contains(Event.current.mousePosition);
            _g.Tracked(backRect, "‹", _g.Title, 0f, TextAnchor.MiddleCenter, hover ? Color.white : Alpha(White, 0.7f), 1.2f);
            bool back = GUI.Button(backRect, GUIContent.none, GUIStyle.none);
            DrawSections(new Rect(panel.x + 84f, panel.y + 24f, panel.width - 120f, 48f));
            DrawCoins(new Rect(panel.x + 36f, panel.y + 24f, panel.width - 72f, 48f));
            _g.Rule(new Rect(panel.x + 36f, panel.y + 80f, panel.width - 72f, 1f));

            DrawTabs(new Rect(panel.x + 36f, panel.y + 92f, panel.width - 72f, tabRowH - 8f));
            DrawClassRow(new Rect(panel.x + 36f, panel.y + 92f + tabRowH, panel.width - 72f, ClassRowH - 8f), stats, classes.Count);

            float top = panel.y + 96f + tabRowH + ClassRowH;
            float tileW = (panel.width - 72f - (Columns - 1) * Gap) / Columns;
            for (int i = 0; i < n; i++)
            {
                var r = new Rect(panel.x + 36f + i % Columns * (tileW + Gap), top + i / Columns * (tileH + Gap), tileW, tileH);
                if (i >= items)
                {
                    DrawShopTile(r, i, nav);
                    continue;
                }
                switch (_tab)
                {
                    case Locker.Slot.Trail: DrawTile(r, i, Trails[i], nav); break;
                    case Locker.Slot.Blast: DrawTile(r, i, Blasts[i], nav); break;
                    case Locker.Slot.Decal: DrawTile(r, i, Decals[i], nav); break;
                    default: DrawTile(r, i, Skins[i], stats, nav); break;
                }
            }
            if (_section == Section.Shop)
                DrawConfirm(new Rect(panel.x + 36f, top + rows * (tileH + Gap), panel.width - 72f, ConfirmH));
            int f = _focus == ConfirmFocus ? Mathf.Max(0, ArmedIndex) : Mathf.Max(0, _focus);
            string foot = f >= items ? ShopTileNote()
                : _tab switch
                {
                    Locker.Slot.Trail => FootNote(Trails[f]),
                    Locker.Slot.Blast => FootNote(Blasts[f]),
                    Locker.Slot.Decal => FootNote(Decals[f]),
                    _ => FootNote(Skins[f]),
                };
            _g.Foot(panel, foot, (InLoadout
                ? nav.Glyph("ENTER  EQUIP   Q E  PLANE", "A  EQUIP   LB RB  PLANE")
                : nav.Glyph("ENTER  BUY / EQUIP   Q E  PLANE", "A  BUY / EQUIP   LB RB  PLANE")) ?? "");
            return back;
        }

        static readonly string[] RarityNames = { "COMMON", "RARE", "EPIC" };
        static readonly Color[] RarityColors =
        {
            new Color(0.75f, 0.80f, 0.86f), new Color(0.40f, 0.70f, 1f), new Color(1f, 0.72f, 0.25f),
        };
        static readonly string[] SlotNames = { "SKIN", "NOSE ART", "TRAIL", "BLAST" };

        /// <summary>The PRIZES section: a reel / result window, the SPIN button with its price, and the odds of each tier.</summary>
        bool DrawPrizes(float width, float height, float glow)
        {
            _focus = Mathf.Clamp(_focus, SectionRowFocus, 1);
            var pool = PrizeMachine.Pool(P);
            var odds = PrizeMachine.Odds(pool);
            const float panelH = 640f;
            var panel = new Rect(Mathf.Max(48f, width * 0.06f), Mathf.Max(32f, (height - panelH) / 2f), PanelW, panelH);
            _g.Panel(panel, glow);
            var backRect = new Rect(panel.x + 20f, panel.y + 22f, 52f, 52f);
            bool hover = backRect.Contains(Event.current.mousePosition);
            _g.Tracked(backRect, "‹", _g.Title, 0f, TextAnchor.MiddleCenter, hover ? Color.white : Alpha(White, 0.7f), 1.2f);
            bool back = GUI.Button(backRect, GUIContent.none, GUIStyle.none);
            DrawSections(new Rect(panel.x + 84f, panel.y + 24f, panel.width - 120f, 48f));
            DrawCoins(new Rect(panel.x + 36f, panel.y + 24f, panel.width - 72f, 48f));
            _g.Rule(new Rect(panel.x + 36f, panel.y + 80f, panel.width - 72f, 1f));

            var win = new Rect(panel.x + 36f, panel.y + 104f, panel.width - 72f, 150f);
            _g.RoundFill(win, 12f, Alpha(Color.white, 0.05f));
            _g.RoundStroke(win, 12f, 1f, Alpha(Color.white, 0.2f));
            if (Reeling)
            {
                var all = new List<Prize>(pool) { _prize }; // the won prize has left the pool, but the reel can still show it
                var shown = all[(int)(Time.unscaledTime * 14f) % all.Count];
                _g.Tracked(win, shown.Name.ToUpperInvariant(), _g.Title, 3f, TextAnchor.MiddleCenter, Alpha(White, 0.45f), 0.9f);
            }
            else if (_prize != null && _prizeNote == null)
            {
                _g.Tracked(new Rect(win.x, win.y + 16f, win.width, 24f), $"{RarityNames[(int)_prize.Rarity]} {SlotNames[(int)_prize.Slot]}",
                    _g.Hint, 3f, TextAnchor.MiddleCenter, RarityColors[(int)_prize.Rarity]);
                _g.Tracked(new Rect(win.x, win.y + 44f, win.width, 60f), _prize.Name.ToUpperInvariant(), _g.Title, 3f,
                    TextAnchor.MiddleCenter, Color.white, 1.1f);
                _g.Tracked(new Rect(win.x, win.y + 108f, win.width, 24f), "WORN NOW", _g.Hint, 2.4f, TextAnchor.MiddleCenter, Steel);
            }
            else
                _g.Tracked(win, _prizeNote ?? "SPIN FOR A RANDOM COSMETIC YOU DON'T OWN YET", _g.Hint, 2.4f, TextAnchor.MiddleCenter, Steel);

            var btn = new Rect(panel.x + 36f, win.yMax + 20f, panel.width - 72f, 64f);
            bool can = !Reeling && pool.Count > 0;
            bool afford = P.Coins >= PrizeMachine.SpinPrice;
            bool focused = _focus == 0 || btn.Contains(Event.current.mousePosition);
            _g.RoundFill(btn, 12f, Alpha(Color.white, focused && can ? 0.16f : 0.06f));
            _g.RoundStroke(btn, 12f, focused ? 2f : 1f, Alpha(Color.white, focused ? 0.9f : 0.3f));
            _g.Tracked(btn, pool.Count == 0 ? "ALL COLLECTED" : $"SPIN  ·  {Coins(PrizeMachine.SpinPrice)} COINS", _g.Item, 3f,
                TextAnchor.MiddleCenter, pool.Count > 0 && !afford ? new Color(0.85f, 0.45f, 0.40f) : Color.white);
            if (GUI.Button(btn, GUIContent.none, GUIStyle.none))
            {
                _focus = 0;
                Spin();
            }

            var gift = new Rect(btn.x, btn.yMax + 12f, btn.width, 48f);
            var wait = FreeGift.Remaining(P.LastGiftUtcTicks, System.DateTime.UtcNow);
            bool giftReady = wait == System.TimeSpan.Zero;
            bool giftFocus = _focus == 1 || gift.Contains(Event.current.mousePosition);
            _g.RoundFill(gift, 12f, Alpha(Color.white, giftFocus && giftReady ? 0.16f : 0.06f));
            _g.RoundStroke(gift, 12f, giftFocus ? 2f : 1f, Alpha(Color.white, giftFocus ? 0.9f : 0.3f));
            _g.Tracked(gift, giftReady ? $"FREE GIFT  ·  CLAIM {Coins(FreeGift.Coins)} COINS" : $"FREE GIFT  ·  NEXT IN {FreeGift.Countdown(wait)}",
                _g.Item, 2.6f, TextAnchor.MiddleCenter, giftReady ? Color.white : Alpha(White, 0.5f), 0.85f);
            if (GUI.Button(gift, GUIContent.none, GUIStyle.none))
            {
                _focus = 1;
                ClaimGift();
            }

            float y = gift.yMax + 24f;
            _g.Tracked(new Rect(panel.x + 36f, y, panel.width - 72f, 24f), "ODDS ON THE NEXT SPIN", _g.Hint, 2.4f, TextAnchor.MiddleLeft, Steel);
            y += 30f;
            for (int i = 0; i < 3; i++)
            {
                var r = (Rarity)i;
                int left = 0;
                foreach (var p in pool)
                    if (p.Rarity == r)
                        left++;
                var row = new Rect(panel.x + 36f, y + i * 34f, panel.width - 72f, 28f);
                _g.Tracked(row, RarityNames[i], _g.Item, 2.6f, TextAnchor.MiddleLeft, RarityColors[i], 0.85f);
                _g.Tracked(row, $"{left} LEFT   {odds[r]:0.#}%", _g.Item, 2f, TextAnchor.MiddleRight, Alpha(White, left > 0 ? 0.9f : 0.4f), 0.85f);
            }
            _g.Foot(panel, "YOU NEVER WIN SOMETHING YOU OWN. RARITY FOLLOWS SHOP PRICE", "");
            return back;
        }

        static IStoreBackend Store => Purchases.Backend;

        static string PriceOf(StoreProduct p) => Store?.PriceText(p.Id) ?? p.UsdText;

        /// <summary>Opens the store's checkout for <paramref name="product"/>; the note on the panel says how it ended.</summary>
        void BuyForMoney(StoreProduct product)
        {
            if (product == null || _buying)
                return;
            var store = Store;
            if (store == null || !store.Ready)
            {
                _storeNote = "THE STORE ISN'T AVAILABLE RIGHT NOW";
                return;
            }
            _buying = true;
            _storeNote = "WAITING FOR THE STORE…";
            store.Buy(product.Id, receipt =>
            {
                _buying = false;
                _storeNote = receipt.Status switch
                {
                    ReceiptStatus.Validated => Purchases.Apply(P, receipt) == Purchases.Outcome.Granted
                        ? $"+{Coins(product.Coins)} COINS" : "ALREADY BOUGHT",
                    ReceiptStatus.Cancelled => "PURCHASE CANCELLED",
                    ReceiptStatus.Pending => "WAITING FOR APPROVAL. IT ARRIVES ONCE APPROVED",
                    _ => "THE PURCHASE DIDN'T GO THROUGH. YOU HAVEN'T BEEN CHARGED",
                };
            });
        }

        static readonly Color Gold = new(1f, 0.82f, 0.35f);

        /// <summary>The COINS section's rows: the four packs, then CONFIRM.</summary>
        static int CoinRows => ConfirmRow + 1;
        static int ConfirmRow => StoreProducts.Packs.Length;

        /// <summary>A pack row picks that pack (the keyboard moves on to CONFIRM); CONFIRM buys the picked one.</summary>
        void PressCoinRow(int row)
        {
            if (row < ConfirmRow)
            {
                if (Purchases.CoinPacksAllowed(Purchases.Region) && Store != null && !_buying)
                {
                    _pack = row;
                    _storeNote = null;
                    _focus = ConfirmRow;
                }
                return;
            }
            if (_pack >= 0 && _pack < ConfirmRow && !_buying)
            {
                var pack = StoreProducts.CoinPacks()[_pack];
                _pack = -1;
                BuyForMoney(pack);
            }
        }

        /// <summary>The COINS section: a row per coin pack with its bonus and the store's price, and CONFIRM under them.</summary>
        bool DrawCoinStore(float width, float height, float glow)
        {
            int rows = CoinRows;
            _focus = Mathf.Clamp(_focus, SectionRowFocus, rows - 1);
            bool allowed = Purchases.CoinPacksAllowed(Purchases.Region);
            var store = Store;
            const float rowH = 76f;
            float panelH = 104f + rows * (rowH + 12f) + 140f;
            if (!allowed)
                _pack = -1;
            var panel = new Rect(Mathf.Max(48f, width * 0.06f), Mathf.Max(32f, (height - panelH) / 2f), PanelW, panelH);
            _g.Panel(panel, glow);
            var backRect = new Rect(panel.x + 20f, panel.y + 22f, 52f, 52f);
            bool hover = backRect.Contains(Event.current.mousePosition);
            _g.Tracked(backRect, "‹", _g.Title, 0f, TextAnchor.MiddleCenter, hover ? Color.white : Alpha(White, 0.7f), 1.2f);
            bool back = GUI.Button(backRect, GUIContent.none, GUIStyle.none);
            DrawSections(new Rect(panel.x + 84f, panel.y + 24f, panel.width - 120f, 48f));
            DrawCoins(new Rect(panel.x + 36f, panel.y + 24f, panel.width - 72f, 48f));
            _g.Rule(new Rect(panel.x + 36f, panel.y + 80f, panel.width - 72f, 1f));

            var packs = StoreProducts.CoinPacks();
            float y = panel.y + 104f;
            for (int i = 0; i < rows; i++)
            {
                var r = new Rect(panel.x + 36f, y + i * (rowH + 12f), panel.width - 72f, rowH);
                bool live = !_buying && (i < packs.Count ? allowed && store != null : _pack >= 0);
                bool focused = _focus == i || r.Contains(Event.current.mousePosition);
                bool picked = i == _pack;
                _g.RoundFill(r, 12f, Alpha(i == ConfirmRow && live ? Gold : Color.white, picked ? 0.2f : focused && live ? 0.16f : 0.06f));
                _g.RoundStroke(r, 12f, picked ? 2.5f : focused ? 2f : 1f,
                    picked ? Gold : Alpha(Color.white, focused ? 0.9f : 0.3f));
                var tint = live ? Color.white : Alpha(White, 0.4f);
                var inner = new Rect(r.x + 24f, r.y, r.width - 48f, r.height);
                if (i == ConfirmRow)
                {
                    string label = _pack >= 0
                        ? $"CONFIRM  ·  BUY {Coins(packs[_pack].Coins)} COINS FOR {PriceOf(packs[_pack])}"
                        : "PICK A PACK, THEN CONFIRM";
                    _g.Tracked(r, label, _g.Item, 2.6f, TextAnchor.MiddleCenter, live ? Gold : Alpha(White, 0.4f), 0.85f);
                }
                else
                {
                    var p = packs[i];
                    _g.Tracked(inner, (picked ? "✓  " : "") + $"{Coins(p.Coins)} COINS", _g.Item, 2.6f, TextAnchor.MiddleLeft, picked ? Gold : tint);
                    if (p.BonusPercent > 0)
                        _g.Tracked(inner, $"+{p.BonusPercent}% BONUS", _g.Hint, 2.4f, TextAnchor.MiddleCenter,
                            live ? Gold : Alpha(Steel, 0.5f));
                    _g.Tracked(inner, allowed ? PriceOf(p) : "—", _g.Item, 2.4f, TextAnchor.MiddleRight, tint);
                }
                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    _focus = i;
                    PressCoinRow(i);
                }
            }

            var note = new Rect(panel.x + 36f, y + rows * (rowH + 12f) + 8f, panel.width - 72f, 40f);
            string text = _storeNote
                ?? (!allowed ? "COIN PACKS AREN'T SOLD IN YOUR REGION. EVERYTHING CAN STILL BE EARNED IN PLAY"
                    : store == null ? "THE STORE ISN'T AVAILABLE ON THIS BUILD"
                    : "COINS BUY COSMETICS ONLY. NOTHING FOR SALE CHANGES HOW A PLANE FLIES");
            _g.Tracked(note, text, _g.Hint, 2.2f, TextAnchor.MiddleCenter, _storeNote != null ? Color.white : Steel);
            _g.Foot(panel, "ONE-OFF PURCHASES. NO SUBSCRIPTIONS", "");
            return back;
        }

        /// <summary>LOADOUT and SHOP in the header: the open one bright, outlined while the keyboard focus is on the row.</summary>
        void DrawSections(Rect r)
        {
            // as large as fits beside the coin counter, which shares the row
            float room = r.width - CoinsWidth() - 24f, full = 0f;
            for (int i = 0; i < SectionNames.Length; i++)
                full += _g.TrackedWidth(SectionNames[i], _g.Title, 4.2f, 0.8f) + 24f + (i > 0 ? 12f : 0f);
            float fit = Mathf.Clamp(room / full, 0.6f, 1f);
            float tracking = 4.2f * fit, scale = 0.8f * fit;
            float x = r.x;
            for (int i = 0; i < SectionNames.Length; i++)
            {
                float w = _g.TrackedWidth(SectionNames[i], _g.Title, tracking, scale) + 24f;
                var cell = new Rect(x - 12f, r.y, w, r.height);
                bool open = i == (int)_section;
                bool hover = cell.Contains(Event.current.mousePosition);
                _g.Tracked(cell, SectionNames[i], _g.Title, tracking, TextAnchor.MiddleCenter,
                    open ? Color.white : Alpha(White, hover ? 0.75f : 0.38f), scale);
                if (open && _focus == SectionRowFocus)
                    _g.RoundStroke(cell, 8f, 1.5f, Alpha(Color.white, 0.8f));
                if (GUI.Button(cell, GUIContent.none, GUIStyle.none) && !open)
                    ShowSection((Section)i);
                x += w + 12f;
            }
        }

        /// <summary>
        /// The four slots: the open one bright and underlined, outlined while the keyboard focus is on the row. In the
        /// loadout each names what's worn there, with how many of the slot's items the player owns.
        /// </summary>
        void DrawTabs(Rect r)
        {
            var names = InLoadout ? LoadoutTabNames : ShopTabNames;
            float w = r.width / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                var tab = new Rect(r.x + i * w, r.y, w, r.height);
                bool open = i == (int)_tab;
                bool hover = tab.Contains(Event.current.mousePosition);
                var color = open ? Color.white : Alpha(White, hover ? 0.85f : 0.5f);
                if (InLoadout)
                {
                    var (worn, owned, total) = SlotSummary((Locker.Slot)i);
                    _g.Tracked(new Rect(tab.x, tab.y + 2f, tab.width, 22f), $"{names[i]}  {owned}/{total}", _g.Hint, 2f,
                        TextAnchor.MiddleCenter, open ? Steel : Alpha(Steel, 0.7f));
                    _g.Tracked(new Rect(tab.x + 6f, tab.y + 24f, tab.width - 12f, tab.height - 30f), worn.ToUpperInvariant(),
                        _g.Item, 1.6f, TextAnchor.MiddleCenter, color, 0.8f);
                }
                else
                    _g.Tracked(tab, names[i], _g.Item, 3f, TextAnchor.MiddleCenter, color);
                if (open)
                    _g.Fill(new Rect(tab.center.x - 40f, tab.yMax - 3f, 80f, 2f), _g.Faded(Color.white));
                if (open && _focus == TabRowFocus)
                    _g.RoundStroke(tab, 8f, 1.5f, Alpha(Color.white, 0.8f));
                if (GUI.Button(tab, GUIContent.none, GUIStyle.none) && !open)
                    ShowTab((Locker.Slot)i);
            }
        }

        /// <summary>A slot's worn item's name and the owned / listed counts, for its loadout tab.</summary>
        static (string worn, int owned, int total) SlotSummary(Locker.Slot slot)
        {
            var p = P;
            switch (slot)
            {
                case Locker.Slot.Decal:
                {
                    var c = DecalCatalog.Current;
                    var (owned, total) = Locker.Count(p, c.Decals, d => p.OwnsDecal(d.id));
                    var worn = c.Resolve(p.EquippedDecal);
                    return (worn.displayName ?? worn.id, owned, total);
                }
                case Locker.Slot.Trail:
                {
                    var c = TrailCatalog.Current;
                    var (owned, total) = Locker.Count(p, c.Trails, t => p.OwnsTrail(t.id));
                    var worn = c.Resolve(p.EquippedTrail);
                    return (worn.displayName ?? worn.id, owned, total);
                }
                case Locker.Slot.Blast:
                {
                    var c = ExplosionCatalog.Current;
                    var (owned, total) = Locker.Count(p, c.Explosions, b => p.OwnsExplosion(b.id));
                    var worn = c.Resolve(p.EquippedExplosion);
                    return (worn.displayName ?? worn.id, owned, total);
                }
                default:
                {
                    var c = SkinCatalog.Current;
                    var listed = c.ShopSkins(p);
                    var (owned, total) = Locker.Count(p, listed, s => p.Owns(s.id));
                    var worn = c.Resolve(p.EquippedSkin);
                    return (worn.displayName ?? worn.id, owned, total);
                }
            }
        }

        /// <summary>How wide the coin counter draws: the number, a gap and COINS.</summary>
        float CoinsWidth() => _g.TrackedWidth(Coins(P.Coins), _g.Numeral, 1.5f) + 12f + _g.TrackedWidth("COINS", _g.Hint, 2.4f);

        void DrawCoins(Rect r)
        {
            const string unit = "COINS";
            float unitW = _g.TrackedWidth(unit, _g.Hint, 2.4f);
            _g.Tracked(new Rect(r.xMax - unitW, r.y, unitW, r.height), unit, _g.Hint, 2.4f, TextAnchor.MiddleRight, Steel);
            _g.Tracked(new Rect(r.x, r.y, r.width - unitW - 12f, r.height), Coins(P.Coins), _g.Numeral, 1.5f, TextAnchor.MiddleRight, Color.white);
        }

        void DrawClassRow(Rect r, FlightStats stats, int classCount)
        {
            string name = stats != null ? stats.displayName.ToUpperInvariant() : "";
            _g.Tracked(r, name, _g.Item, 3f, TextAnchor.MiddleCenter, Color.white);
            if (classCount < 2)
                return;
            float textW = _g.TrackedWidth(name, _g.Item, 3f);
            var left = new Rect(r.center.x - textW / 2f - 64f, r.y, 44f, r.height);
            var right = new Rect(r.center.x + textW / 2f + 20f, r.y, 44f, r.height);
            _g.Tracked(left, "‹", _g.Item, 0f, TextAnchor.MiddleCenter, Alpha(White, left.Contains(Event.current.mousePosition) ? 1f : 0.6f), 1.3f);
            _g.Tracked(right, "›", _g.Item, 0f, TextAnchor.MiddleCenter, Alpha(White, right.Contains(Event.current.mousePosition) ? 1f : 0.6f), 1.3f);
            if (GUI.Button(left, GUIContent.none, GUIStyle.none)) _class = MenuMath.Step(_class, -1, classCount);
            if (GUI.Button(right, GUIContent.none, GUIStyle.none)) _class = MenuMath.Step(_class, 1, classCount);
        }

        /// <summary>
        /// Under the shop grid: CONFIRM · BUY TIGER FOR 700 COINS (gold) once an item is picked, else a dim PICK AN
        /// ITEM, THEN CONFIRM.
        /// </summary>
        void DrawConfirm(Rect r)
        {
            int i = ArmedIndex;
            bool live = i >= 0;
            bool focused = _focus == ConfirmFocus || (live && r.Contains(Event.current.mousePosition));
            _g.RoundFill(r, 12f, Alpha(live ? Gold : Color.white, focused && live ? 0.2f : 0.06f));
            _g.RoundStroke(r, 12f, focused ? 2f : 1f, Alpha(Color.white, focused ? 0.9f : 0.3f));
            string label = "PICK AN ITEM, THEN CONFIRM";
            if (live)
            {
                var (name, price) = _tab switch
                {
                    Locker.Slot.Decal => (Decals[i].displayName ?? Decals[i].id, Decals[i].price),
                    Locker.Slot.Trail => (Trails[i].displayName ?? Trails[i].id, Trails[i].price),
                    Locker.Slot.Blast => (Blasts[i].displayName ?? Blasts[i].id, Blasts[i].price),
                    _ => (Skins[i].displayName ?? Skins[i].id, Skins[i].price),
                };
                label = $"CONFIRM  ·  BUY {name.ToUpperInvariant()} FOR {Coins(price)} COINS";
            }
            _g.Tracked(r, label, _g.Item, 2.6f, TextAnchor.MiddleCenter, live ? Gold : Alpha(White, 0.4f), 0.85f);
            if (live && GUI.Button(r, GUIContent.none, GUIStyle.none))
            {
                _focus = ConfirmFocus;
                ConfirmBuy();
            }
        }

        /// <summary>A tile's frame and focus, hover-to-focus, and its press; <paramref name="body"/> draws the inside.</summary>
        void DrawFrame(Rect r, int index, bool equipped, MenuNav nav, System.Action<bool> body)
        {
            bool hover = r.Contains(Event.current.mousePosition);
            if (hover && nav.MouseMoved && Event.current.type == EventType.Repaint && _focus != index)
                _focus = index; // the pick stays: CONFIRM sits under the grid
            bool focused = index == _focus;
            _g.RoundFill(r, 10f, Alpha(Color.white, focused ? 0.10f : 0.04f));
            _g.RoundStroke(r, 10f, focused ? 2f : 1f, Alpha(Color.white, focused ? 0.9f : equipped ? 0.45f : 0.14f));
            body(focused);
            if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                Press(index);
        }

        /// <summary>A tile's frame, name and status, and its press; <paramref name="swatch"/> draws its look.</summary>
        void DrawTile(Rect r, int index, string id, string displayName, int price, ShopOffer offer, MenuNav nav,
            System.Action<Rect> swatch)
        {
            DrawFrame(r, index, offer == ShopOffer.Equipped, nav, focused =>
            {
                float swatchH = r.height - TileTextH - 10f;
                swatch(new Rect(r.x + 10f, r.y + 10f, r.width - 20f, swatchH));
                var tint = focused ? Color.white : Alpha(White, 0.85f);
                string name = (displayName ?? id).ToUpperInvariant();
                _g.Tracked(new Rect(r.x + 14f, r.y + swatchH + 16f, r.width - 28f, 26f), name, _g.Item, 2.2f, TextAnchor.MiddleLeft, tint, 0.85f);
                if (_armed == id)
                    _g.RoundStroke(r, 10f, 2.5f, Gold);
                var (status, color) = Status(id, price, offer);
                _g.Tracked(new Rect(r.x + 14f, r.y + swatchH + 42f, r.width - 28f, 22f), status, _g.Hint, 2f, TextAnchor.MiddleLeft, color);
            });
        }

        /// <summary>The loadout's last tile: SHOP, with how many of this slot's items are still to buy.</summary>
        void DrawShopTile(Rect r, int index, MenuNav nav)
        {
            DrawFrame(r, index, false, nav, focused =>
            {
                float swatchH = r.height - TileTextH - 10f;
                var swatch = new Rect(r.x + 10f, r.y + 10f, r.width - 20f, swatchH);
                _g.RoundStroke(swatch, 8f, 1f, Alpha(Color.white, focused ? 0.5f : 0.2f));
                _g.Tracked(swatch, "›", _g.Title, 0f, TextAnchor.MiddleCenter, Alpha(White, focused ? 1f : 0.6f), 1.4f);
                var tint = focused ? Color.white : Alpha(White, 0.85f);
                _g.Tracked(new Rect(r.x + 14f, r.y + swatchH + 16f, r.width - 28f, 26f), "SHOP", _g.Item, 2.2f, TextAnchor.MiddleLeft, tint, 0.85f);
                int left = ToBuy();
                _g.Tracked(new Rect(r.x + 14f, r.y + swatchH + 42f, r.width - 28f, 22f), left > 0 ? $"{left} MORE" : "ALL OWNED",
                    _g.Hint, 2f, TextAnchor.MiddleLeft, Steel);
            });
        }

        /// <summary>How many of the open slot's shop items the player doesn't own yet.</summary>
        int ToBuy()
        {
            var (_, owned, total) = SlotSummary(_tab);
            return total - owned;
        }

        void DrawTile(Rect r, int index, SkinCatalog.Skin skin, FlightStats stats, MenuNav nav) =>
            DrawTile(r, index, skin.id, skin.displayName, skin.price, Shop.OfferFor(P, skin), nav, s => DrawSwatch(s, skin, stats));

        void DrawTile(Rect r, int index, TrailCatalog.Trail trail, MenuNav nav) =>
            DrawTile(r, index, trail.id, trail.displayName, trail.price, Shop.OfferFor(P, trail), nav, s => DrawSwatch(s, trail));

        void DrawTile(Rect r, int index, DecalCatalog.Decal decal, MenuNav nav) =>
            DrawTile(r, index, decal.id, decal.displayName, decal.price, Shop.OfferFor(P, decal), nav, s => DrawSwatch(s, decal));

        void DrawTile(Rect r, int index, ExplosionCatalog.Explosion blast, MenuNav nav) =>
            DrawTile(r, index, blast.id, blast.displayName, blast.price, Shop.OfferFor(P, blast), nav, s => DrawSwatch(s, blast));

        /// <summary>
        /// The skin's look: its shop preview, else this class's skin texture over a neutral grey (the factory finish is the
        /// grey alone).
        /// </summary>
        void DrawSwatch(Rect r, SkinCatalog.Skin skin, FlightStats stats)
        {
            _g.Fill(r, Body);
            var texture = skin.preview != null ? skin.preview : skin.TextureFor(stats);
            if (texture == null)
                return;
            var c = GUI.color;
            GUI.color = _g.Faded(Color.white);
            GUI.DrawTexture(r, texture, ScaleMode.ScaleAndCrop);
            GUI.color = c;
        }

        /// <summary>The emblem itself, from the nose art atlas, centred on the factory grey ("no emblem" is the grey alone).</summary>
        void DrawSwatch(Rect r, DecalCatalog.Decal decal)
        {
            _g.Fill(r, Body);
            var catalog = DecalCatalog.Current;
            if (!catalog.Draws(decal))
                return;
            var cell = catalog.CellRect(decal);
            float side = r.height;
            var c = GUI.color;
            GUI.color = _g.Faded(Color.white);
            GUI.DrawTextureWithTexCoords(new Rect(r.center.x - side / 2f, r.y, side, side), catalog.Atlas,
                new Rect(cell.x, cell.y, cell.z, cell.w));
            GUI.color = c;
        }

        /// <summary>
        /// The trail's colours as a band widening from left to right like the trail itself, fading as it does, on a sky
        /// blue; a team trail shows both team colours, top and bottom. "No trail" is the sky alone.
        /// </summary>
        void DrawSwatch(Rect r, TrailCatalog.Trail trail)
        {
            _g.Fill(r, _g.Faded(new Color(0.16f, 0.22f, 0.32f)));
            if (trail.IsNone)
                return;
            const int slices = 24;
            float w = r.width / slices;
            Color teamA = TeamColor(0), teamB = TeamColor(1);
            var colors = PlaneTrail.Colors(trail, teamA);
            for (int i = 0; i < slices; i++)
            {
                float t = (i + 0.5f) / slices;
                float h = Mathf.Lerp(0.2f, 0.85f, t) * r.height;
                var slice = new Rect(r.x + i * w, r.center.y - h / 2f, w + 0.5f, h);
                var c = colors.Evaluate(t);
                if (trail.teamTinted)
                {
                    _g.Fill(new Rect(slice.x, slice.y, slice.width, h / 2f), _g.Faded(Alpha(teamA, c.a)));
                    _g.Fill(new Rect(slice.x, slice.center.y, slice.width, h / 2f), _g.Faded(Alpha(teamB, c.a)));
                }
                else
                    _g.Fill(slice, _g.Faded(c));
            }
        }

        /// <summary>
        /// The blast's colours as a starburst on the sky: rays of chunky squares flung out from a bright centre, each ray
        /// one of its colours (a team blast alternates both team colours).
        /// </summary>
        void DrawSwatch(Rect r, ExplosionCatalog.Explosion blast)
        {
            _g.Fill(r, _g.Faded(new Color(0.16f, 0.22f, 0.32f)));
            var colors = blast.TeamTinted ? new[] { TeamColor(0), TeamColor(1) } : blast.swatch;
            if (colors == null || colors.Length == 0)
                return;
            const int rays = 12, dots = 4;
            var c0 = r.center;
            float reach = r.height * 0.46f;
            for (int i = 0; i < rays; i++)
            {
                float a = (i + 0.5f) / rays * Mathf.PI * 2f;
                var dir = new Vector2(Mathf.Cos(a) * 1.5f, Mathf.Sin(a)); // wider than tall, like the tile
                var color = colors[i % colors.Length];
                for (int k = 1; k <= dots; k++)
                {
                    float t = k / (float)dots;
                    float size = Mathf.Lerp(9f, 5f, t);
                    var p = c0 + dir * (reach * t);
                    _g.Fill(new Rect(p.x - size / 2f, p.y - size / 2f, size, size), _g.Faded(Alpha(color, Mathf.Lerp(1f, 0.55f, t))));
                }
            }
            _g.Fill(new Rect(c0.x - 8f, c0.y - 8f, 16f, 16f), _g.Faded(Color.white));
        }

        static Color TeamColor(int team) => PlaneVisuals.TeamColors != null ? PlaneVisuals.TeamColors(team)
            : team == 0 ? new Color(0.35f, 0.6f, 1f) : new Color(1f, 0.38f, 0.32f);

        (string, Color) Status(string id, int price, ShopOffer offer) => offer switch
        {
            ShopOffer.Equipped => ("EQUIPPED", Color.white),
            ShopOffer.Owned => ("OWNED", Steel),
            ShopOffer.Buy when _armed == id => ($"✓  {Coins(price)} COINS", Gold),
            ShopOffer.Buy => (price > 0 ? $"{Coins(price)} COINS" : "FREE", Alpha(White, 0.9f)),
            _ => ($"{Coins(price)} COINS", new Color(0.85f, 0.45f, 0.40f)),
        };

        string FootNote(SkinCatalog.Skin skin) =>
            FootNote(skin.id, skin.price, Shop.OfferFor(P, skin), "EVERY SKIN FITS ALL 4 PLANES");

        string FootNote(DecalCatalog.Decal decal) =>
            FootNote(decal.id, decal.price, Shop.OfferFor(P, decal), "NOSE ART GOES ON EVERY PLANE, OVER ANY SKIN");

        string FootNote(TrailCatalog.Trail trail) =>
            FootNote(trail.id, trail.price, Shop.OfferFor(P, trail), "TRAILS FLY BEHIND A HEALTHY PLANE");

        string FootNote(ExplosionCatalog.Explosion blast) =>
            FootNote(blast.id, blast.price, Shop.OfferFor(P, blast), "BLASTS GO OFF WHEN YOU ARE SHOT DOWN");

        string FootNote(string id, int price, ShopOffer offer, string otherwise) => offer switch
        {
            ShopOffer.Buy when _armed == id => "CONFIRM BELOW TO BUY IT AND WEAR IT",
            ShopOffer.TooDear => $"{Coins(price - P.Coins)} MORE COINS NEEDED",
            _ => otherwise,
        };

        string ShopTileNote()
        {
            int left = ToBuy();
            return left > 0 ? $"{left} MORE {ShopTabNames[(int)_tab]} IN THE SHOP" : $"YOU OWN EVERY ONE OF THE {ShopTabNames[(int)_tab]}";
        }

        static string Coins(int n) => n.ToString("#,0", CultureInfo.InvariantCulture);
    }
}
