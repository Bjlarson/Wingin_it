using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Profile;
using static WingingIt.UI.GlassGUI;

namespace WingingIt.UI
{
    /// <summary>
    /// The SHOP screen off the main menu (Phase 9a, Design/development-plan.md#phase-9a--plane-skins-first-slice-decided-2026-11-03):
    /// the coin counter, a SKINS / TRAILS tab row, a ‹ class › row, and a tile per skin or smoke trail with its swatch,
    /// name and price (or OWNED / EQUIPPED). Pressing a tile follows <see cref="Shop.Press"/> (or <see cref="Shop.PressTrail"/>):
    /// equip, or arm then buy and wear. A glass panel on the left; the hangar plane shows the highlighted skin, or the
    /// highlighted trail as a still ribbon, in the chosen class on the right (the caller drives that from
    /// <see cref="ClassIndex"/>, <see cref="OnTrails"/>, <see cref="FocusedSkin"/> and <see cref="FocusedTrail"/>).
    /// Keyboard / gamepad: Up from the top row of tiles reaches the tabs, Left / Right there switch them. Call
    /// <see cref="HandleInput"/> from Update and <see cref="Draw"/> from OnGUI.
    /// </summary>
    public sealed class ShopPanel
    {
        const float PanelW = 720f, TabRowH = 56f, ClassRowH = 64f, TileH = 156f, Gap = 16f, SwatchH = 86f;
        const int Columns = 3;

        readonly GlassGUI _g;
        int _focus; // the highlighted tile; -1 is the tab row
        int _class;
        bool _trails; // the TRAILS tab is open
        string _armed; // the priced skin or trail waiting for its confirming press

        public ShopPanel(GlassGUI g) => _g = g;

        static PlayerProfile P => PlayerProfile.Current;
        static IReadOnlyList<SkinCatalog.Skin> Skins => SkinCatalog.Current.ShopSkins(P);
        static IReadOnlyList<TrailCatalog.Trail> Trails => TrailCatalog.Current.Trails;
        int Count => _trails ? Trails.Count : Skins.Count;

        /// <summary>The class the hangar plane shows the skins and trails on.</summary>
        public int ClassIndex => _class;

        /// <summary>The TRAILS tab is open: the hangar plane should show <see cref="FocusedTrail"/>.</summary>
        public bool OnTrails => _trails;

        /// <summary>The highlighted skin's id on the SKINS tab (the hangar plane wears it), else the equipped one.</summary>
        public string FocusedSkin
        {
            get
            {
                var skins = Skins;
                return _trails ? P.EquippedSkin : skins[Mathf.Clamp(_focus, 0, skins.Count - 1)].id;
            }
        }

        /// <summary>The highlighted trail's id on the TRAILS tab, else the equipped one.</summary>
        public string FocusedTrail
        {
            get
            {
                var trails = Trails;
                return _trails ? trails[Mathf.Clamp(_focus, 0, trails.Count - 1)].id : P.EquippedTrail;
            }
        }

        /// <summary>Opens on the SKINS tab at the equipped skin, shown on <paramref name="classIndex"/> (the class picked last).</summary>
        public void Open(int classIndex)
        {
            _class = classIndex;
            ShowTab(false);
        }

        /// <summary>Switches to the SKINS (false) or TRAILS (true) tab, on the tile worn now.</summary>
        void ShowTab(bool trails)
        {
            _trails = trails;
            _armed = null;
            _focus = 0;
            if (trails)
            {
                var list = Trails;
                for (int i = 0; i < list.Count; i++)
                    if (list[i].id == P.EquippedTrail)
                        _focus = i;
            }
            else
            {
                var list = Skins;
                for (int i = 0; i < list.Count; i++)
                    if (list[i].id == P.EquippedSkin)
                        _focus = i;
            }
        }

        /// <summary>
        /// Keyboard / gamepad: arrows move round the grid (Up from its top row reaches the tabs), Q / E (LB / RB) change
        /// class. True when the player backs out.
        /// </summary>
        public bool HandleInput(MenuNav nav, int classCount)
        {
            if (nav.Back)
                return true;
            if (nav.PrevTab) _class = MenuMath.Step(_class, -1, classCount);
            if (nav.NextTab) _class = MenuMath.Step(_class, 1, classCount);
            if (_focus < 0) // on the tab row
            {
                if (nav.Left || nav.Right)
                {
                    ShowTab(!_trails);
                    _focus = -1;
                }
                else if (nav.Down || nav.Confirm)
                    _focus = 0;
                return false;
            }
            int n = Count;
            int was = _focus;
            if (nav.Left) _focus = MenuMath.Step(_focus, -1, n);
            if (nav.Right) _focus = MenuMath.Step(_focus, 1, n);
            if (nav.Up) _focus = _focus - Columns >= 0 ? _focus - Columns : -1;
            if (nav.Down && _focus / Columns < (n - 1) / Columns) _focus = Mathf.Min(_focus + Columns, n - 1);
            if (_focus != was)
                _armed = null;
            if (nav.Confirm && _focus >= 0)
                Press(_focus);
            return false;
        }

        void Press(int index)
        {
            if (index < 0 || index >= Count)
                return;
            _focus = index;
            if (_trails)
                Shop.PressTrail(P, TrailCatalog.Current, Trails[index].id, ref _armed);
            else
                Shop.Press(P, SkinCatalog.Current, Skins[index].id, ref _armed);
        }

        /// <summary>Draws the panel. True when the back arrow was clicked.</summary>
        public bool Draw(float width, float height, MenuNav nav, float glow, IReadOnlyList<FlightStats> classes)
        {
            int n = Count;
            _focus = Mathf.Clamp(_focus, -1, n - 1);
            _class = classes.Count > 0 ? Mathf.Clamp(_class, 0, classes.Count - 1) : 0;
            var stats = classes.Count > 0 ? classes[_class] : null;

            int rows = (n + Columns - 1) / Columns;
            float panelH = 96f + TabRowH + ClassRowH + rows * (TileH + Gap) + 64f;
            var panel = new Rect(Mathf.Max(48f, width * 0.06f), Mathf.Max(40f, (height - panelH) / 2f), PanelW, panelH);
            _g.Panel(panel, glow);
            var backRect = new Rect(panel.x + 20f, panel.y + 22f, 52f, 52f);
            bool hover = backRect.Contains(Event.current.mousePosition);
            _g.Tracked(backRect, "‹", _g.Title, 0f, TextAnchor.MiddleCenter, hover ? Color.white : Alpha(White, 0.7f), 1.2f);
            bool back = GUI.Button(backRect, GUIContent.none, GUIStyle.none);
            _g.Tracked(new Rect(panel.x + 84f, panel.y + 24f, panel.width - 120f, 48f), "SHOP", _g.Title, 5.6f, TextAnchor.MiddleLeft, Color.white);
            DrawCoins(new Rect(panel.x + 36f, panel.y + 24f, panel.width - 72f, 48f));
            _g.Rule(new Rect(panel.x + 36f, panel.y + 80f, panel.width - 72f, 1f));

            DrawTabs(new Rect(panel.x + 36f, panel.y + 92f, panel.width - 72f, TabRowH - 8f));
            DrawClassRow(new Rect(panel.x + 36f, panel.y + 92f + TabRowH, panel.width - 72f, ClassRowH - 8f), stats, classes.Count);

            float top = panel.y + 96f + TabRowH + ClassRowH;
            float tileW = (panel.width - 72f - (Columns - 1) * Gap) / Columns;
            for (int i = 0; i < n; i++)
            {
                var r = new Rect(panel.x + 36f + i % Columns * (tileW + Gap), top + i / Columns * (TileH + Gap), tileW, TileH);
                if (_trails)
                    DrawTile(r, i, Trails[i], nav);
                else
                    DrawTile(r, i, Skins[i], stats, nav);
            }
            int f = Mathf.Max(0, _focus);
            _g.Foot(panel, _trails ? FootNote(Trails[f]) : FootNote(Skins[f]),
                nav.Glyph("ENTER  BUY / EQUIP   Q E  PLANE", "A  BUY / EQUIP   LB RB  PLANE") ?? "");
            return back;
        }

        /// <summary>SKINS and TRAILS: the open one bright and underlined, outlined while the keyboard focus is on the row.</summary>
        void DrawTabs(Rect r)
        {
            string[] names = { "SKINS", "TRAILS" };
            float w = r.width / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                var tab = new Rect(r.x + i * w, r.y, w, r.height);
                bool open = (i == 1) == _trails;
                bool hover = tab.Contains(Event.current.mousePosition);
                var color = open ? Color.white : Alpha(White, hover ? 0.85f : 0.5f);
                _g.Tracked(tab, names[i], _g.Item, 3f, TextAnchor.MiddleCenter, color);
                if (open)
                    _g.Fill(new Rect(tab.center.x - 40f, tab.yMax - 3f, 80f, 2f), _g.Faded(Color.white));
                if (open && _focus < 0)
                    _g.RoundStroke(tab, 8f, 1.5f, Alpha(Color.white, 0.8f));
                if (GUI.Button(tab, GUIContent.none, GUIStyle.none) && !open)
                    ShowTab(i == 1);
            }
        }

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

        /// <summary>A tile's frame, name and status, and its press; <paramref name="swatch"/> draws its look.</summary>
        void DrawTile(Rect r, int index, string id, string displayName, int price, ShopOffer offer, MenuNav nav,
            System.Action<Rect> swatch)
        {
            bool hover = r.Contains(Event.current.mousePosition);
            if (hover && nav.MouseMoved && Event.current.type == EventType.Repaint && _focus != index)
            {
                _focus = index;
                _armed = null;
            }
            bool focused = index == _focus;
            _g.RoundFill(r, 10f, Alpha(Color.white, focused ? 0.10f : 0.04f));
            _g.RoundStroke(r, 10f, focused ? 2f : 1f, Alpha(Color.white, focused ? 0.9f : offer == ShopOffer.Equipped ? 0.45f : 0.14f));

            swatch(new Rect(r.x + 10f, r.y + 10f, r.width - 20f, SwatchH));

            var tint = focused ? Color.white : Alpha(White, 0.85f);
            string name = (displayName ?? id).ToUpperInvariant();
            _g.Tracked(new Rect(r.x + 14f, r.y + SwatchH + 16f, r.width - 28f, 26f), name, _g.Item, 2.2f, TextAnchor.MiddleLeft, tint, 0.85f);
            var (status, color) = Status(id, price, offer);
            _g.Tracked(new Rect(r.x + 14f, r.y + SwatchH + 42f, r.width - 28f, 22f), status, _g.Hint, 2f, TextAnchor.MiddleLeft, color);

            if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                Press(index);
        }

        void DrawTile(Rect r, int index, SkinCatalog.Skin skin, FlightStats stats, MenuNav nav) =>
            DrawTile(r, index, skin.id, skin.displayName, skin.price, Shop.OfferFor(P, skin), nav, s => DrawSwatch(s, skin, stats));

        void DrawTile(Rect r, int index, TrailCatalog.Trail trail, MenuNav nav) =>
            DrawTile(r, index, trail.id, trail.displayName, trail.price, Shop.OfferFor(P, trail), nav, s => DrawSwatch(s, trail));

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

        static Color TeamColor(int team) => PlaneVisuals.TeamColors != null ? PlaneVisuals.TeamColors(team)
            : team == 0 ? new Color(0.35f, 0.6f, 1f) : new Color(1f, 0.38f, 0.32f);

        (string, Color) Status(string id, int price, ShopOffer offer) => offer switch
        {
            ShopOffer.Equipped => ("EQUIPPED", Color.white),
            ShopOffer.Owned => ("OWNED", Steel),
            ShopOffer.Buy when _armed == id => ("CONFIRM?", Color.white),
            ShopOffer.Buy => (price > 0 ? $"{Coins(price)} COINS" : "FREE", Alpha(White, 0.9f)),
            _ => ($"{Coins(price)} COINS", new Color(0.85f, 0.45f, 0.40f)),
        };

        string FootNote(SkinCatalog.Skin skin) =>
            FootNote(skin.id, skin.price, Shop.OfferFor(P, skin), "EVERY SKIN FITS ALL 4 PLANES");

        string FootNote(TrailCatalog.Trail trail) =>
            FootNote(trail.id, trail.price, Shop.OfferFor(P, trail), "TRAILS FLY BEHIND A HEALTHY PLANE");

        string FootNote(string id, int price, ShopOffer offer, string otherwise) => offer switch
        {
            ShopOffer.Buy when _armed == id => $"PRESS AGAIN TO BUY FOR {Coins(price)}",
            ShopOffer.TooDear => $"{Coins(price - P.Coins)} MORE COINS NEEDED",
            _ => otherwise,
        };

        static string Coins(int n) => n.ToString("#,0", CultureInfo.InvariantCulture);
    }
}
