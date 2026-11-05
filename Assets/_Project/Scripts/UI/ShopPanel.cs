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
    /// the coin counter, a ‹ class › row, and a tile per skin with its swatch, name and price (or OWNED / EQUIPPED).
    /// Pressing a tile follows <see cref="Shop.Press"/>: equip, or arm then buy and wear. A glass panel on the left; the
    /// hangar plane wears the highlighted skin in the chosen class on the right (the caller drives that from
    /// <see cref="ClassIndex"/> and <see cref="FocusedSkin"/>). Call <see cref="HandleInput"/> from Update and
    /// <see cref="Draw"/> from OnGUI.
    /// </summary>
    public sealed class ShopPanel
    {
        const float PanelW = 720f, ClassRowH = 64f, TileH = 156f, Gap = 16f, SwatchH = 86f;
        const int Columns = 3;

        readonly GlassGUI _g;
        int _focus;
        int _class;
        string _armed; // the priced skin waiting for its confirming press

        public ShopPanel(GlassGUI g) => _g = g;

        static PlayerProfile P => PlayerProfile.Current;
        static IReadOnlyList<SkinCatalog.Skin> Skins => SkinCatalog.Current.ShopSkins(P);

        /// <summary>The class the hangar plane shows the skins on.</summary>
        public int ClassIndex => _class;

        /// <summary>The highlighted skin's id: the hangar plane wears it.</summary>
        public string FocusedSkin
        {
            get
            {
                var skins = Skins;
                return skins[Mathf.Clamp(_focus, 0, skins.Count - 1)].id;
            }
        }

        /// <summary>Opens on the equipped skin, shown on <paramref name="classIndex"/> (the class picked last).</summary>
        public void Open(int classIndex)
        {
            _class = classIndex;
            _armed = null;
            _focus = 0;
            var skins = Skins;
            for (int i = 0; i < skins.Count; i++)
                if (skins[i].id == P.EquippedSkin)
                    _focus = i;
        }

        /// <summary>Keyboard / gamepad: arrows move round the grid, Q / E (LB / RB) change class. True when the player backs out.</summary>
        public bool HandleInput(MenuNav nav, int classCount)
        {
            if (nav.Back)
                return true;
            int n = Skins.Count;
            int was = _focus;
            if (nav.Left) _focus = MenuMath.Step(_focus, -1, n);
            if (nav.Right) _focus = MenuMath.Step(_focus, 1, n);
            if (nav.Up && _focus - Columns >= 0) _focus -= Columns;
            if (nav.Down && _focus / Columns < (n - 1) / Columns) _focus = Mathf.Min(_focus + Columns, n - 1);
            if (_focus != was)
                _armed = null;
            if (nav.PrevTab) _class = MenuMath.Step(_class, -1, classCount);
            if (nav.NextTab) _class = MenuMath.Step(_class, 1, classCount);
            if (nav.Confirm)
                Press(_focus);
            return false;
        }

        void Press(int index)
        {
            var skins = Skins;
            if (index < 0 || index >= skins.Count)
                return;
            _focus = index;
            Shop.Press(P, SkinCatalog.Current, skins[index].id, ref _armed);
        }

        /// <summary>Draws the panel. True when the back arrow was clicked.</summary>
        public bool Draw(float width, float height, MenuNav nav, float glow, IReadOnlyList<FlightStats> classes)
        {
            var skins = Skins;
            _focus = Mathf.Clamp(_focus, 0, skins.Count - 1);
            _class = classes.Count > 0 ? Mathf.Clamp(_class, 0, classes.Count - 1) : 0;
            var stats = classes.Count > 0 ? classes[_class] : null;

            int rows = (skins.Count + Columns - 1) / Columns;
            float panelH = 96f + ClassRowH + rows * (TileH + Gap) + 64f;
            var panel = new Rect(Mathf.Max(48f, width * 0.06f), Mathf.Max(40f, (height - panelH) / 2f), PanelW, panelH);
            _g.Panel(panel, glow);
            var backRect = new Rect(panel.x + 20f, panel.y + 22f, 52f, 52f);
            bool hover = backRect.Contains(Event.current.mousePosition);
            _g.Tracked(backRect, "‹", _g.Title, 0f, TextAnchor.MiddleCenter, hover ? Color.white : Alpha(White, 0.7f), 1.2f);
            bool back = GUI.Button(backRect, GUIContent.none, GUIStyle.none);
            _g.Tracked(new Rect(panel.x + 84f, panel.y + 24f, panel.width - 120f, 48f), "SHOP", _g.Title, 5.6f, TextAnchor.MiddleLeft, Color.white);
            DrawCoins(new Rect(panel.x + 36f, panel.y + 24f, panel.width - 72f, 48f));
            _g.Rule(new Rect(panel.x + 36f, panel.y + 80f, panel.width - 72f, 1f));

            DrawClassRow(new Rect(panel.x + 36f, panel.y + 92f, panel.width - 72f, ClassRowH - 8f), stats, classes.Count);

            float top = panel.y + 96f + ClassRowH;
            float tileW = (panel.width - 72f - (Columns - 1) * Gap) / Columns;
            for (int i = 0; i < skins.Count; i++)
            {
                var r = new Rect(panel.x + 36f + i % Columns * (tileW + Gap), top + i / Columns * (TileH + Gap), tileW, TileH);
                DrawTile(r, i, skins[i], stats, nav);
            }
            _g.Foot(panel, FootNote(skins[_focus]),
                nav.Glyph("ENTER  BUY / EQUIP   Q E  PLANE", "A  BUY / EQUIP   LB RB  PLANE") ?? "");
            return back;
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

        void DrawTile(Rect r, int index, SkinCatalog.Skin skin, FlightStats stats, MenuNav nav)
        {
            bool hover = r.Contains(Event.current.mousePosition);
            if (hover && nav.MouseMoved && Event.current.type == EventType.Repaint && _focus != index)
            {
                _focus = index;
                _armed = null;
            }
            bool focused = index == _focus;
            var offer = Shop.OfferFor(P, skin);
            _g.RoundFill(r, 10f, Alpha(Color.white, focused ? 0.10f : 0.04f));
            _g.RoundStroke(r, 10f, focused ? 2f : 1f, Alpha(Color.white, focused ? 0.9f : offer == ShopOffer.Equipped ? 0.45f : 0.14f));

            DrawSwatch(new Rect(r.x + 10f, r.y + 10f, r.width - 20f, SwatchH), skin, stats);

            var tint = focused ? Color.white : Alpha(White, 0.85f);
            string name = (skin.displayName ?? skin.id).ToUpperInvariant();
            _g.Tracked(new Rect(r.x + 14f, r.y + SwatchH + 16f, r.width - 28f, 26f), name, _g.Item, 2.2f, TextAnchor.MiddleLeft, tint, 0.85f);
            var (status, color) = Status(skin, offer);
            _g.Tracked(new Rect(r.x + 14f, r.y + SwatchH + 42f, r.width - 28f, 22f), status, _g.Hint, 2f, TextAnchor.MiddleLeft, color);

            if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                Press(index);
        }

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

        (string, Color) Status(SkinCatalog.Skin skin, ShopOffer offer) => offer switch
        {
            ShopOffer.Equipped => ("EQUIPPED", Color.white),
            ShopOffer.Owned => ("OWNED", Steel),
            ShopOffer.Buy when _armed == skin.id => ("CONFIRM?", Color.white),
            ShopOffer.Buy => (skin.price > 0 ? $"{Coins(skin.price)} COINS" : "FREE", Alpha(White, 0.9f)),
            _ => ($"{Coins(skin.price)} COINS", new Color(0.85f, 0.45f, 0.40f)),
        };

        string FootNote(SkinCatalog.Skin skin)
        {
            switch (Shop.OfferFor(P, skin))
            {
                case ShopOffer.Buy when _armed == skin.id:
                    return $"PRESS AGAIN TO BUY FOR {Coins(skin.price)}";
                case ShopOffer.TooDear:
                    return $"{Coins(skin.price - P.Coins)} MORE COINS NEEDED";
                default:
                    return "EVERY SKIN FITS ALL 4 PLANES";
            }
        }

        static string Coins(int n) => n.ToString("#,0", CultureInfo.InvariantCulture);
    }
}
