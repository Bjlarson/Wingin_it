using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using WingingIt.Bots;
using WingingIt.CameraSystem;
using WingingIt.Flight;
using WingingIt.Maps;
using WingingIt.Net;
using WingingIt.Match;
using WingingIt.Settings;
using static WingingIt.UI.GlassGUI;

namespace WingingIt.UI
{
    /// <summary>
    /// Every screen outside the cockpit, drawn with IMGUI over the <see cref="MatchManager"/>
    /// (Design/06-UI-UX/front-end-menus.md): the main menu over the player's plane in its hangar, the game mode cards,
    /// the map cards, class select, the 3-2-1, the clock + team score bar in play, the in-match menu (Esc / Start /
    /// ☰, the match keeps running) with the live scoreboard, Settings, and the end-of-match scoreboard. In play it also
    /// draws the class picker (while dead, and parked + repaired at home with Tab or CHANGE PLANE). Everything works
    /// with mouse, keyboard (arrows, Enter, Esc, Q / E), gamepad (D-pad / stick, A, B, LB / RB) and touch, through
    /// <see cref="MenuNav"/>. Styled to Design/06-UI-UX/glass-menu-style-guide.html through <see cref="GlassGUI"/>.
    /// </summary>
    public class MatchScreens : MonoBehaviour
    {
        [SerializeField] MatchManager match;
        [Tooltip("Circles the parked plane in the hangar; pulls back through the doors on PLAY.")]
        [SerializeField] MenuCamera menuCamera;
        [Tooltip("For the read-only bindings list in Settings.")]
        [SerializeField] InputActionAsset actions;

        const float ReferenceHeight = 1080f;
        float _height = ReferenceHeight; // the virtual screen height this frame (1080 at 100% UI scale)
        Rect _bleed; // the whole screen in virtual units, past the safe area, for full-screen washes
        float _uiScale = 1f;             // the UI scale setting, held while its slider is dragged
        static readonly string[] DifficultyNames = { "Easy", "Normal", "Hard" };

        /// <summary>Which screen of the menu phase is up.</summary>
        enum Front
        {
            Main,
            GameMode,
            Map,
            /// <summary>The PILOT screen: suit, helmet and canopy, previewed on the menu pilot.</summary>
            Pilot,
            /// <summary>The HANGAR screen: the LOADOUT (equip what you own) and the SHOP, previewed on the hangar plane.</summary>
            Hangar,
        }

        // Main menu rows (keyboard / gamepad focus): PLAY, HANGAR, PILOT, then the gear and QUIT in the corner.
        const int MainPlay = 0, MainHangar = 1, MainPilot = 2, MainSettings = 3, MainQuit = 4;
        // In-match menu rows.
        const int MenuResume = 0, MenuSettings = 1, MenuLeave = 2;

        readonly GlassGUI _g = new();
        readonly MenuNav _nav = new();
        SettingsPanel _settings;
        PilotPanel _pilot;
        HangarPanel _hangar;
        bool _settingsOpen;
        Front _front;
        int _focus;
        int _mode;           // highlighted game mode card (index into GameModeInfo.All)
        List<int> _cards;    // the cards on the game mode screen (modes in development only in dev builds)
        int _modeRow;        // 0 = the card, 1 = its BOTS row
        int _map;            // highlighted map card (index into MapInfo.All)
        int _highlight = -1; // highlighted class card on class select
        bool _leaveArmed;    // LEAVE MATCH pressed once: the next press confirms
        object _screen;
        float _shownAt;

        const string OnlinePref = "menu.online";
        /// <summary>The game mode screen queues for an online match (FIND MATCH) instead of starting one with bots here.</summary>
        static bool Online
        {
            get => PlayerPrefs.GetInt(OnlinePref, 0) == 1;
            set => PlayerPrefs.SetInt(OnlinePref, value ? 1 : 0);
        }

        static bool CanQuit => !Application.isMobilePlatform && Application.platform != RuntimePlatform.WebGLPlayer;

        void Awake()
        {
            useGUILayout = false; // no GUILayout here: skips IMGUI's layout pass
            _settings = new SettingsPanel(_g, actions);
            _pilot = new PilotPanel(_g);
            _hangar = new HangarPanel(_g);
            _cards = GameModeInfo.MenuCards(Debug.isDebugBuild);
        }

        void OnDestroy() => _g.Dispose();

        // ---------- Input ----------

        void Update()
        {
            if (match == null || match.IsDismissed)
                return;
            _nav.Read();
            TrackScreen();
            if (match.IsLoadingMap)
                return; // the loading screen takes no input

            if (_settingsOpen && match.Phase != MatchPhase.Menu && !match.MenuOpen)
                _settingsOpen = false; // time ran out with Settings open over the match
            if (_settingsOpen)
            {
                if (_settings.HandleInput(_nav))
                    CloseSettings();
                return;
            }

            switch (match.Phase)
            {
                case MatchPhase.Menu: MenuInput(); break;
                case MatchPhase.ClassSelect: ClassSelectInput(); break;
                case MatchPhase.Countdown:
                case MatchPhase.Playing: PlayInput(); break;
                case MatchPhase.Ended: ScoreboardInput(); break;
            }
        }

        /// <summary>What's on screen, to re-run the open glow when it changes.</summary>
        object ScreenKey() => (match.Phase, _front, _settingsOpen, match.MenuOpen, match.Picker, match.IsSpectating, match.IsLoadingMap);

        /// <summary>Notes when the screen changes, for the open glow and the fade-in. Checked in OnGUI too, so a screen
        /// opened by input this frame starts faded out rather than flashing in for a frame.</summary>
        void TrackScreen()
        {
            var screen = ScreenKey();
            if (Equals(screen, _screen))
                return;
            _screen = screen;
            _shownAt = Time.unscaledTime;
        }

        void MenuInput()
        {
            if (menuCamera != null && menuCamera.IsMoving && (_nav.Confirm || _nav.Back))
            {
                menuCamera.Skip(); // the pull-back is skippable
                return;
            }
            if (_front == Front.Pilot)
            {
                if (_pilot.HandleInput(_nav))
                    ClosePilot();
                return;
            }
            if (_front == Front.Hangar)
            {
                if (_hangar.HandleInput(_nav, match.Classes.Count))
                    CloseHangar();
                else if (_hangar.OnTrails)
                    match.PreviewTrail(_hangar.ClassIndex, _hangar.FocusedTrail);
                else if (_hangar.OnExplosions)
                    match.PreviewExplosion(_hangar.ClassIndex, _hangar.FocusedExplosion);
                else if (_hangar.OnDecals)
                    match.PreviewDecal(_hangar.ClassIndex, _hangar.FocusedDecal);
                else
                    match.PreviewSkin(_hangar.ClassIndex, _hangar.FocusedSkin);
                return;
            }
            if (_front == Front.Main)
            {
                int rows = CanQuit ? 5 : 4;
                if (_nav.Up) _focus = MenuMath.Step(_focus, -1, rows);
                if (_nav.Down) _focus = MenuMath.Step(_focus, 1, rows);
                if (_nav.Confirm)
                    ActivateMain(_focus);
                return;
            }
            if (_front == Front.Map)
            {
                MapInput();
                return;
            }

            int pos = Mathf.Max(0, _cards.IndexOf(_mode));
            var mode = GameModeInfo.All[_cards[pos]];
            if (QuickJoin.IsBusy)
            {
                if (_nav.Confirm || _nav.Back)
                    QuickJoin.Cancel(); // the card's CANCEL
                return;
            }
            if (_nav.PrevTab || _nav.NextTab)
                SetOnline(!Online);
            if (Online)
                _modeRow = 0; // the server sets the length and the bots
            else if (_nav.Up || _nav.Down)
            {
                // rows: 0 the card, 1 TIME (if the mode has options), 2 BOTS (if it has difficulty)
                var rows = new List<int> { 0 };
                if (mode.HasLengthOptions) rows.Add(1);
                if (mode.HasBotDifficulty) rows.Add(2);
                int at = Mathf.Max(0, rows.IndexOf(_modeRow));
                _modeRow = rows[((at + (_nav.Down ? 1 : -1)) % rows.Count + rows.Count) % rows.Count];
            }
            int dir = _nav.Left ? -1 : _nav.Right ? 1 : 0;
            if (dir != 0)
            {
                if (_modeRow == 1)
                    StepLength(mode, dir);
                else if (_modeRow == 2 || (_cards.Count == 1 && mode.HasBotDifficulty))
                    StepDifficulty(mode, dir);
                else
                    _mode = _cards[Mathf.Clamp(pos + dir, 0, _cards.Count - 1)];
            }
            if (_nav.Confirm)
                ConfirmMode();
            else if (_nav.Back)
                BackToMain();
        }

        void ActivateMain(int row)
        {
            switch (row)
            {
                case MainPlay:
                    _front = Front.GameMode;
                    _mode = Mathf.Max(0, match.ModeIndex);
                    _modeRow = 0;
                    if (menuCamera != null)
                        menuCamera.PullBack();
                    break;
                case MainHangar:
                    OpenHangar();
                    break;
                case MainPilot:
                    OpenPilot();
                    break;
                case MainSettings:
                    OpenSettings();
                    break;
                case MainQuit:
                    Quit();
                    break;
            }
        }

        void BackToMain()
        {
            _front = Front.Main;
            _focus = MainPlay;
            if (menuCamera != null)
                menuCamera.ReturnToHangar();
        }

        /// <summary>PILOT: the camera swings round to the menu pilot, who turns to face it under an open canopy.</summary>
        void OpenPilot()
        {
            _front = Front.Pilot;
            _pilot.Open();
            if (menuCamera != null)
                menuCamera.ShowPilot(true);
            if (MenuPilot.Current != null)
                MenuPilot.Current.Showcase = true;
        }

        void ClosePilot()
        {
            _front = Front.Main;
            _focus = MainPilot;
            if (menuCamera != null)
                menuCamera.ShowPilot(false);
            if (MenuPilot.Current != null)
                MenuPilot.Current.Showcase = false;
        }

        /// <summary>HANGAR, on its LOADOUT: the hangar plane wears the highlighted cosmetic; the camera keeps circling it.</summary>
        void OpenHangar()
        {
            _front = Front.Hangar;
            _hangar.Open(match.SelectedClass);
        }

        void CloseHangar()
        {
            _front = Front.Main;
            _focus = MainHangar;
            match.EndSkinPreview();
        }

        void SetOnline(bool online)
        {
            Online = online;
            QuickJoin.Clear();
            _modeRow = 0;
        }

        void ConfirmMode()
        {
            if (!GameModeInfo.All[_mode].IsPlayable)
                return; // in development: the card shows, PLAY doesn't
            if (Online)
            {
                // Online: no map pick or class select here; the server has the map, and the plane is the last one picked.
                QuickJoin.Clear();
                QuickJoin.Find(GameModeInfo.All[_mode].Id, match.SelectedClass);
                return;
            }
            match.SelectMode(_mode);
            _front = Front.Map;
            _map = match.MapIndex;
        }

        void MapInput()
        {
            int n = MapInfo.All.Count;
            if (_nav.Left) _map = Mathf.Clamp(_map - 1, 0, n - 1);
            if (_nav.Right) _map = Mathf.Clamp(_map + 1, 0, n - 1);
            if (_nav.Confirm)
                ConfirmMap();
            else if (_nav.Back)
                _front = Front.GameMode;
        }

        void ConfirmMap()
        {
            _highlight = match.SelectedClass;
            match.SelectMap(_map);
            match.OpenClassSelect();
        }

        void StepLength(GameModeInfo mode, int dir)
        {
            int at = Mathf.Max(0, System.Array.IndexOf(mode.LengthOptions, mode.CurrentLength));
            match.SetLength(mode, mode.LengthOptions[Mathf.Clamp(at + dir, 0, mode.LengthOptions.Length - 1)]);
        }

        void StepDifficulty(GameModeInfo mode, int dir) =>
            match.SetDifficulty(mode, (BotDifficulty)Mathf.Clamp((int)MatchManager.DifficultyFor(mode) + dir, 0, DifficultyNames.Length - 1));

        void ClassSelectInput()
        {
            int n = match.Classes.Count;
            if (_highlight < 0)
                _highlight = match.SelectedClass;
            if (_nav.Left) _highlight = MenuMath.Step(_highlight, -1, n);
            if (_nav.Right) _highlight = MenuMath.Step(_highlight, 1, n);
            match.PreviewClass(_highlight); // the highlighted plane waits in the hangar
            if (_nav.Back)
            {
                _front = Front.Map;
                match.BackToMenu();
            }
            else if (_nav.Confirm)
                match.SelectClass(_highlight);
            var keyboard = Keyboard.current;
            if (keyboard != null)
                for (int i = 0; i < n && i < 4; i++)
                    if (keyboard[Key.Digit1 + i].wasPressedThisFrame)
                        match.SelectClass(i);
        }

        void PlayInput()
        {
            bool toggle = _nav.Back || _nav.MenuButton;
            if (!match.MenuOpen)
            {
                if (toggle)
                {
                    // Esc closes an open airfield picker first; a second Esc opens the menu.
                    if (_nav.Back && match.Picker == ClassPicker.Airfield)
                        match.CloseAirfieldPicker();
                    else if (!(_nav.PadBack && !_nav.MenuButton && !(Keyboard.current?.escapeKey.wasPressedThisFrame ?? false)))
                        OpenMenu(); // the gamepad's B is Boost in flight, so only Esc / Start open the menu
                    return;
                }
                if (match.IsSpectating)
                    SpectateInput();
                else
                    PickerInput();
                return;
            }

            if (_nav.Up || _nav.Down)
            {
                _focus = MenuMath.Step(_focus, _nav.Up ? -1 : 1, 3);
                _leaveArmed = false;
            }
            if (_nav.Confirm)
                ActivateMenu(_focus);
            else if (toggle)
            {
                if (_leaveArmed && !_nav.MenuButton)
                    _leaveArmed = false;
                else
                    match.CloseMenu();
            }
        }

        void OpenMenu()
        {
            match.OpenMenu();
            _focus = MenuResume;
            _leaveArmed = false;
        }

        void ActivateMenu(int row)
        {
            _focus = row;
            switch (row)
            {
                case MenuResume:
                    match.CloseMenu();
                    break;
                case MenuSettings:
                    _leaveArmed = false;
                    OpenSettings();
                    break;
                case MenuLeave:
                    if (_leaveArmed)
                        match.ReturnToMainMenu();
                    else
                        _leaveArmed = true;
                    break;
            }
        }

        void PickerInput()
        {
            if (match.Phase != MatchPhase.Playing)
                return;
            var keyboard = Keyboard.current;
            var pad = Gamepad.current;
            bool tab = keyboard != null && keyboard.tabKey.wasPressedThisFrame;
            bool padToggle = pad != null && pad.buttonNorth.wasPressedThisFrame; // Y: change plane / next spawn field
            if (match.Picker == ClassPicker.None)
            {
                _pickerWas = false;
                if (tab || padToggle)
                    match.OpenAirfieldPicker();
                return;
            }
            if (!_pickerWas)
            {
                _pickerWas = true;
                _pickHighlight = match.SelectedClass;
                return; // the press that opened the picker must not also pick
            }
            int n = match.Classes.Count;
            if (_nav.Left) _pickHighlight = MenuMath.Step(_pickHighlight, -1, n);
            if (_nav.Right) _pickHighlight = MenuMath.Step(_pickHighlight, 1, n);
            if (tab || padToggle)
            {
                if (match.Picker == ClassPicker.Airfield)
                {
                    match.CloseAirfieldPicker();
                    return;
                }
                match.CycleSpawnField(keyboard != null && keyboard.shiftKey.isPressed ? -1 : 1);
            }
            if (_nav.Confirm)
            {
                PickInPlay(_pickHighlight);
                return;
            }
            if (keyboard == null)
                return;
            for (int i = 0; i < 4; i++)
                if (keyboard[Key.Digit1 + i].wasPressedThisFrame)
                    PickInPlay(i);
        }

        bool _pickerWas;
        int _pickHighlight;

        /// <summary>Out of lives: left / right (or the shoulder buttons) switch the survivor being watched.</summary>
        void SpectateInput()
        {
            var pad = Gamepad.current;
            if (_nav.Left || (pad != null && pad.leftShoulder.wasPressedThisFrame))
                match.CycleSpectated(-1);
            else if (_nav.Right || (pad != null && pad.rightShoulder.wasPressedThisFrame))
                match.CycleSpectated(1);
        }

        void PickInPlay(int index)
        {
            if (match.Picker == ClassPicker.Respawn)
                match.ChooseRespawnClass(index);
            else
                match.ChangeClassAtAirfield(index);
        }

        const int ScorePlayAgain = 0, ScoreMenu = 1, ScoreDouble = 2;

        /// <summary>The scoreboard's buttons left to right: PLAY AGAIN, the ad double while it's offered, MAIN MENU.</summary>
        int[] ScoreboardButtons() =>
            match.CoinDouble != null && match.CoinDouble.Offered(Profile.RewardedAds.Backend)
                ? new[] { ScorePlayAgain, ScoreDouble, ScoreMenu }
                : new[] { ScorePlayAgain, ScoreMenu };

        void ScoreboardInput()
        {
            var buttons = ScoreboardButtons();
            int at = Mathf.Max(0, Array.IndexOf(buttons, _focus));
            _focus = buttons[at];
            if (_nav.Left || _nav.Up)
                _focus = buttons[MenuMath.Step(at, -1, buttons.Length)];
            else if (_nav.Right || _nav.Down)
                _focus = buttons[MenuMath.Step(at, 1, buttons.Length)];
            if (_nav.Confirm)
                PressScoreboard(_focus);
            else if (_nav.Back)
                match.ReturnToMainMenu();
        }

        void PressScoreboard(int button)
        {
            switch (button)
            {
                case ScoreMenu: match.ReturnToMainMenu(); break;
                case ScoreDouble: match.CoinDouble?.Watch(Profile.PlayerProfile.Current, Profile.RewardedAds.Backend); break;
                default: match.PlayAgain(); break;
            }
        }

        /// <summary>WATCH AD � +N, LOADING AD while none is ready, AD PLAYING while one is on.</summary>
        string DoubleLabel()
        {
            var offer = match.CoinDouble;
            if (offer.Current == Profile.DoubleCoinsOffer.State.Showing)
                return "AD PLAYING";
            if (!offer.CanWatch(Profile.RewardedAds.Backend))
                return "LOADING AD";
            return offer.LastResult is Profile.AdResult.Failed or Profile.AdResult.Skipped
                ? $"TRY AGAIN � +{offer.Bonus:#,0}"
                : $"WATCH AD � +{offer.Bonus:#,0}";
        }

        void OpenSettings()
        {
            _settings.Open();
            _settingsOpen = true;
        }

        void CloseSettings() => _settingsOpen = false;

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ---------- Drawing ----------

        void OnGUI()
        {
            if (match == null || match.IsDismissed)
                return;
            _g.EnsureStyles();
            TrackScreen();
            // UI scale (shared with the HUD): a bigger scale is a smaller virtual screen, so edge-anchored items stay put.
            if (!_settings.Dragging)
                _uiScale = GameSettings.Current.Data.hudScale;
            // Inside the safe area, and never narrower than 16:9 (a tablet scales down to fit instead of clipping).
            var (origin, scale, width, height) = MenuMath.Fit(Screen.height, Screen.safeArea, _uiScale);
            GUI.matrix = Matrix4x4.TRS(origin, Quaternion.identity, new Vector3(scale, scale, 1f));
            _height = height;
            _bleed = new Rect(-origin.x / scale, -origin.y / scale, Screen.width / scale, Screen.height / scale);
            // A new screen fades in (the backdrop, score bar and menu button stay put; IMGUI can't keep the old one up).
            _g.Opacity = MenuMath.PanelFade(Time.unscaledTime - _shownAt);

            switch (match.Phase)
            {
                case MatchPhase.Menu:
                    if (_settingsOpen)
                        DrawSettings(width, true);
                    else if (_front == Front.Main)
                        DrawMainMenu(width);
                    else if (_front == Front.Pilot)
                        DrawPilot(width);
                    else if (_front == Front.Hangar)
                        DrawHangar(width);
                    else if (_front == Front.Map)
                        DrawMaps(width);
                    else
                        DrawGameModes(width);
                    break;
                case MatchPhase.ClassSelect:
                    if (match.IsLoadingMap)
                        DrawLoading(width);
                    else
                        DrawClassSelect(width);
                    break;
                case MatchPhase.Countdown:
                case MatchPhase.Playing:
                    if (match.Phase == MatchPhase.Countdown)
                        DrawCountdown(width);
                    else if (match.IsSpectating)
                        DrawSpectating(width);
                    else if (match.Picker != ClassPicker.None)
                        DrawPicker(width);
                    else if (match.CanChangeClassAtAirfield && !match.MenuOpen)
                        DrawSwapPrompt(width);
                    _g.Opacity = 1f;
                    if (!match.MenuOpen)
                        DrawScoreBar(width);
                    _g.Opacity = MenuMath.PanelFade(Time.unscaledTime - _shownAt);
                    if (match.MenuOpen)
                    {
                        if (_settingsOpen)
                            DrawSettings(width, true);
                        else
                            DrawInMatchMenu(width);
                    }
                    else if (ShowMenuButton)
                    {
                        _g.Opacity = 1f;
                        DrawMenuButton(width);
                    }
                    break;
                case MatchPhase.Ended: DrawScoreboard(width); break;
            }
            _g.Opacity = 1f;
        }

        /// <summary>The dark wash behind a screen, at full strength while the screen itself fades in.</summary>
        void Backdrop(float width)
        {
            float fade = _g.Opacity;
            _g.Opacity = 1f;
            _g.Fill(_bleed, Dim); // the whole screen, notch and all
            _g.Opacity = fade;
        }

        /// <summary>Outer glow: 14% when a screen opens, settling to 7% over 180 ms.</summary>
        float OpenGlow()
        {
            float t = Mathf.Clamp01((Time.unscaledTime - _shownAt) / 0.18f);
            return Mathf.Lerp(GlowOpen, GlowRest, t);
        }

        /// <summary>Focus follows the mouse when it moves over a row.</summary>
        void HoverFocus(Rect r, int row, ref int focus)
        {
            if (_nav.MouseMoved && Event.current.type == EventType.Repaint && r.Contains(Event.current.mousePosition))
                focus = row;
        }

        /// <summary>The bottom hint strip, in the last device's glyphs (nothing on touch).</summary>
        void HintStrip(float width, string keys, string pad)
        {
            string text = _nav.Glyph(keys, pad);
            if (string.IsNullOrEmpty(text))
                return;
            _g.Shadowed(new Rect(0f, _height - 52f, width, 28f), text, _g.Hint, 3f, TextAnchor.MiddleCenter, Alpha(White, 0.75f));
        }

        void DrawSettings(float width, bool dim)
        {
            if (dim)
                Backdrop(width);
            if (_settings.Draw(width, _height, _nav, OpenGlow()))
                CloseSettings();
        }

        // ---------- Main menu ----------

        void DrawMainMenu(float width)
        {
            // Left third: the title, then a one-row glass panel. The hangar and the plane fill the rest.
            float x = Mathf.Max(60f, width * 0.08f);
            _g.Shadowed(new Rect(x, 300f, 700f, 90f), "WINGING IT", _g.Huge, 8f, TextAnchor.MiddleLeft, Color.white, 0.55f);
            _g.Shadowed(new Rect(x + 4f, 392f, 700f, 30f), "ARCADE DOGFIGHTS", _g.Hint, 6f, TextAnchor.MiddleLeft, Alpha(White, 0.8f));

            var panel = new Rect(x, 460f, 420f, 3f * 56f + 40f);
            _g.Panel(panel, OpenGlow());
            var play = new Rect(panel.x, panel.y + 20f, panel.width, 56f);
            HoverFocus(play, MainPlay, ref _focus);
            if (_g.Button(play, "PLAY", _nav.Glyph("ENTER", "A"), _focus == MainPlay, false, false))
                ActivateMain(MainPlay);
            var hangar = new Rect(panel.x, play.yMax, panel.width, 56f);
            HoverFocus(hangar, MainHangar, ref _focus);
            if (_g.Button(hangar, "HANGAR", null, _focus == MainHangar, false, true))
                ActivateMain(MainHangar);
            var pilot = new Rect(panel.x, hangar.yMax, panel.width, 56f);
            HoverFocus(pilot, MainPilot, ref _focus);
            if (_g.Button(pilot, "PILOT", null, _focus == MainPilot, false, true))
                ActivateMain(MainPilot);

            // Corner: the gear (Settings) and, on PC, QUIT. The build version bottom left.
            var gear = new Rect(width - 92f, _height - 92f, 56f, 56f);
            HoverFocus(gear, MainSettings, ref _focus);
            if (IconButton(gear, _focus == MainSettings, DrawGear))
                ActivateMain(MainSettings);
            if (CanQuit)
            {
                var quit = new Rect(gear.x - 120f, gear.y, 108f, 56f);
                HoverFocus(quit, MainQuit, ref _focus);
                bool on = _focus == MainQuit || quit.Contains(Event.current.mousePosition);
                _g.Shadowed(quit, "QUIT", _g.Item, 3f, TextAnchor.MiddleCenter, on ? Color.white : Alpha(White, 0.6f), 0.85f);
                if (_focus == MainQuit)
                    _g.Fill(new Rect(quit.x + 24f, quit.yMax - 10f, quit.width - 48f, 2f), Color.white);
                if (GUI.Button(quit, GUIContent.none, GUIStyle.none))
                    ActivateMain(MainQuit);
            }
            _g.Shadowed(new Rect(width - 736f, 36f, 700f, 36f), $"LEVEL {Profile.PlayerProfile.Current.Level}  ·  {Profile.PlayerProfile.Current.Coins:#,0} COINS", _g.Item, 3f,
                TextAnchor.MiddleRight, Alpha(White, 0.85f), 0.9f);
            if (Profile.FreeGift.IsReady(Profile.PlayerProfile.Current.LastGiftUtcTicks, System.DateTime.UtcNow))
                _g.Shadowed(new Rect(width - 736f, 98f, 700f, 26f), "FREE GIFT WAITING  �  HANGAR > PRIZES", _g.Hint, 2f, TextAnchor.MiddleRight,
                    Alpha(new Color(1f, 0.85f, 0.3f), 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 4f)), 0.9f);
            string cloud = CloudLabel(Profile.ProfileSync.Current);
            if (cloud != null)
                _g.Shadowed(new Rect(width - 436f, 72f, 400f, 24f), cloud, _g.Hint, 2f, TextAnchor.MiddleRight, Alpha(White, 0.5f));
            _g.Shadowed(new Rect(28f, _height - 52f, 400f, 28f), $"V{Application.version}", _g.Hint, 2f, TextAnchor.MiddleLeft, Alpha(White, 0.5f));
            HintStrip(width, "ARROWS  MOVE    ENTER  SELECT", "D-PAD  MOVE    A  SELECT");
        }

        /// <summary>The cloud save's state under the coin count, or null when the game plays from the local save only.</summary>
        static string CloudLabel(Profile.ProfileSync sync) => sync?.State switch
        {
            Profile.ProfileSync.Status.SigningIn => "SIGNING IN…",
            Profile.ProfileSync.Status.Saving => "SAVING…",
            Profile.ProfileSync.Status.Synced => "SAVED TO CLOUD",
            Profile.ProfileSync.Status.Offline => "OFFLINE · SAVED ON THIS DEVICE",
            _ => null,
        };

        void DrawPilot(float width)
        {
            var player = match.Player;
            var visuals = player != null ? player.GetComponent<PlaneVisuals>() : null;
            if (_pilot.Draw(width, _height, _nav, OpenGlow(), visuals != null ? visuals.TeamColor : Color.white))
                ClosePilot();
        }

        void DrawHangar(float width)
        {
            if (_hangar.Draw(width, _height, _nav, OpenGlow(), match.Classes))
                CloseHangar();
        }

        /// <summary>A small round glass button holding an icon. True when clicked.</summary>
        bool IconButton(Rect r, bool focused, System.Action<Rect, Color> icon)
        {
            bool hover = r.Contains(Event.current.mousePosition);
            _g.RoundFill(r, r.width / 2f, new Color(0.12f, 0.13f, 0.15f, 0.72f));
            _g.RoundStroke(r, r.width / 2f, focused ? 2f : 1f, Alpha(Color.white, focused ? 0.9f : hover ? 0.5f : 0.22f));
            icon(r, focused || hover ? Color.white : Alpha(White, 0.75f));
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>A cog: eight rounded teeth round a thick ring.</summary>
        void DrawGear(Rect r, Color c)
        {
            Vector2 center = r.center;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                var tooth = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 11.5f;
                _g.RoundFill(new Rect(tooth.x - 3.5f, tooth.y - 3.5f, 7f, 7f), 2f, c);
            }
            _g.RoundStroke(new Rect(center.x - 10f, center.y - 10f, 20f, 20f), 10f, 5f, c);
        }

        // ---------- Game mode select ----------

        const float CardW = 316f, CardH = 470f, CardGap = 24f;

        void DrawGameModes(float width)
        {
            _g.Fill(_bleed, Alpha(Dim, 0.25f));
            _g.Shadowed(new Rect(0f, 110f, width, 60f), "GAME MODE", _g.Title, 8f, TextAnchor.MiddleCenter, Color.white);
            DrawOnlineToggle(width);

            int n = _cards.Count;
            float total = n * CardW + (n - 1) * CardGap;
            float s = Mathf.Min(1f, (width - 80f) / total); // narrow screens: shrink to fit
            var old = GUI.matrix;
            GUI.matrix = old * Matrix4x4.TRS(new Vector3((width - total * s) / 2f, 230f, 0f), Quaternion.identity, new Vector3(s, s, 1f));
            float glow = OpenGlow();
            for (int k = 0; k < n; k++)
            {
                int i = _cards[k];
                var mode = GameModeInfo.All[i];
                var card = new Rect(k * (CardW + CardGap), 0f, CardW, CardH + 100f);
                if (_nav.MouseMoved && Event.current.type == EventType.Repaint && _mode != i && card.Contains(Event.current.mousePosition))
                {
                    _mode = i; // focus follows the mouse
                    _modeRow = 0;
                }
                bool selected = i == _mode;
                _g.Panel(card, selected ? Mathf.Max(glow, GlowSettle) : glow * 0.5f);

                var head = new Rect(card.x, card.y + 22f, card.width, 44f);
                if (selected && _modeRow == 0)
                    _g.Lit(head, 1f, true);
                string name = mode.Name.ToUpperInvariant();
                float fit = Mathf.Min(1f, (card.width - 56f) / _g.TrackedWidth(name, _g.Item, 3.4f)); // long names shrink
                _g.Tracked(new Rect(card.x + 28f, head.y, card.width - 56f, head.height), name, _g.Item, 3.4f, TextAnchor.MiddleLeft, Color.white, fit);
                _g.Fill(new Rect(card.x + 28f, head.yMax + 8f, card.width - 56f, 1f), Alpha(Color.white, 0.14f));

                DrawModeSketch(new Rect(card.x + 28f, head.yMax + 24f, card.width - 56f, 120f), mode.Sketch);
                GUI.color = _g.Faded(Body);
                GUI.Label(new Rect(card.x + 28f, head.yMax + 158f, card.width - 56f, 96f), mode.Pitch, _g.BodyText);
                GUI.color = Color.white;

                float y = head.yMax + 262f;
                Fact(card, y, "PLAYERS", mode.Players);
                bool online = Online;
                if (online)
                    Fact(card, y + 34f, "BOTS", "FILL EMPTY PLACES");
                else if (mode.HasLengthOptions)
                {
                    // TIME: the round lengths as chips, label on the left
                    _g.Tracked(new Rect(card.x + 28f, y + 34f, 90f, 30f), "TIME", _g.Hint, 2.4f, TextAnchor.MiddleLeft, Steel);
                    var trow = new Rect(card.x, y + 30f, card.width, 38f);
                    if (selected && _modeRow == 1)
                        _g.Lit(trow, 1f, true);
                    float cur = mode.CurrentLength;
                    float tw = (card.width - 56f - 90f) / mode.LengthOptions.Length;
                    for (int t = 0; t < mode.LengthOptions.Length; t++)
                    {
                        var chip = new Rect(card.x + 28f + 90f + t * tw, trow.y + 4f, tw - 6f, trow.height - 8f);
                        bool on = Mathf.Approximately(mode.LengthOptions[t], cur);
                        if (on)
                            _g.RoundFill(chip, 6f, Alpha(Color.white, 0.14f));
                        _g.RoundStroke(chip, 6f, 1f, Alpha(Color.white, on ? 0.6f : 0.12f));
                        _g.Tracked(chip, $"{Mathf.RoundToInt(mode.LengthOptions[t] / 60f)} MIN", _g.Hint, 1.4f, TextAnchor.MiddleCenter, on ? Color.white : Alpha(White, 0.6f));
                        if (GUI.Button(chip, GUIContent.none, GUIStyle.none))
                        {
                            _mode = i;
                            _modeRow = 1;
                            match.SetLength(mode, mode.LengthOptions[t]);
                        }
                    }
                }
                else
                {
                    float len = mode.CurrentLength;
                    Fact(card, y + 34f, "LENGTH", $"{Mathf.FloorToInt(len / 60f)}:{Mathf.RoundToInt(len % 60f):00}");
                }

                if (mode.HasBotDifficulty && !online)
                {
                    // BOTS, then the three levels as chips across the card; each mode keeps its own
                    _g.Tracked(new Rect(card.x + 28f, y + 70f, card.width - 56f, 26f), "BOTS", _g.Hint, 2.4f, TextAnchor.MiddleLeft, Steel);
                    var row = new Rect(card.x, y + 96f, card.width, 48f);
                    if (selected && _modeRow == 2)
                        _g.Lit(row, 1f, true);
                    var level = MatchManager.DifficultyFor(mode);
                    float bw = (card.width - 56f) / DifficultyNames.Length;
                    for (int d = 0; d < DifficultyNames.Length; d++)
                    {
                        var chip = new Rect(row.x + 28f + d * bw, row.y + 6f, bw - 8f, row.height - 12f);
                        bool on = (int)level == d;
                        if (on)
                            _g.RoundFill(chip, 6f, Alpha(Color.white, 0.14f));
                        _g.RoundStroke(chip, 6f, 1f, Alpha(Color.white, on ? 0.6f : 0.12f));
                        _g.Tracked(chip, DifficultyNames[d].ToUpperInvariant(), _g.Hint, 1.6f, TextAnchor.MiddleCenter, on ? Color.white : Alpha(White, 0.6f));
                        if (GUI.Button(chip, GUIContent.none, GUIStyle.none))
                        {
                            _mode = i;
                            _modeRow = 2;
                            match.SetDifficulty(mode, (BotDifficulty)d);
                        }
                    }
                }

                var play = new Rect(card.x, card.yMax - 78f, card.width, 56f);
                bool queued = online && selected && QuickJoin.Current != QuickJoin.State.Idle;
                if (queued)
                {
                    // FINDING MATCH… (or why it stopped) over the card's button, which cancels
                    _g.Tracked(new Rect(card.x + 28f, play.y - 40f, card.width - 56f, 32f), QuickJoin.Status, _g.Hint, 2f,
                        TextAnchor.MiddleCenter, QuickJoin.Current == QuickJoin.State.Failed ? new Color(1f, 0.82f, 0.3f) : Color.white);
                    bool busy = QuickJoin.IsBusy;
                    if (_g.Button(play, busy ? "CANCEL" : "TRY AGAIN", _nav.Glyph(busy ? "ESC" : "ENTER", busy ? "B" : "A"), true, false, true))
                    {
                        if (busy)
                            QuickJoin.Cancel();
                        else
                            ConfirmMode();
                    }
                }
                else if (!mode.IsPlayable)
                    _g.Button(play, "IN DEVELOPMENT", null, false, true, true, TextAnchor.MiddleCenter);
                else if (_g.Button(play, online ? "FIND MATCH" : "PLAY", _nav.Glyph("ENTER", "A"), selected && _modeRow == 0, false, true))
                {
                    _mode = i;
                    ConfirmMode();
                }
                if (GUI.Button(card, GUIContent.none, GUIStyle.none)) // a click or tap anywhere else on the card picks it
                {
                    _mode = i;
                    _modeRow = 0;
                }
            }

            if (BackButton(new Rect(total / 2f - 130f, CardH + 100f + 36f, 260f, 56f)))
                BackToMain();
            GUI.matrix = old;
            if (n == 1)
                HintStrip(width, "Q / E  ONLINE    ARROWS  BOTS    ENTER  PLAY    ESC  BACK", "LB / RB  ONLINE    D-PAD  BOTS    A  PLAY    B  BACK");
            else
                HintStrip(width, "Q / E  ONLINE    LEFT / RIGHT  MODE    UP / DOWN  TIME / BOTS    ENTER  PLAY    ESC  BACK", "LB / RB  ONLINE    D-PAD  MODE / TIME / BOTS    A  PLAY    B  BACK");
        }

        /// <summary>OFFLINE / ONLINE under the title: Q / E (LB / RB) or a click switches.</summary>
        void DrawOnlineToggle(float width)
        {
            string[] labels = { "OFFLINE", "ONLINE" };
            float w = 170f, x = width / 2f - w;
            for (int k = 0; k < 2; k++)
            {
                var chip = new Rect(x + k * w + 4f, 176f, w - 8f, 38f);
                bool on = Online == (k == 1);
                if (on)
                    _g.RoundFill(chip, 6f, Alpha(Color.white, 0.14f));
                _g.RoundStroke(chip, 6f, 1f, Alpha(Color.white, on ? 0.6f : 0.12f));
                _g.Tracked(chip, labels[k], _g.Hint, 2f, TextAnchor.MiddleCenter, on ? Color.white : Alpha(White, 0.6f));
                if (GUI.Button(chip, GUIContent.none, GUIStyle.none) && !QuickJoin.IsBusy)
                    SetOnline(k == 1);
            }
        }

        // ---------- Map select ----------

        const float MapCardH = 470f;

        /// <summary>After the game mode: a card per map, laid out like the mode cards. PLAY goes on to class select.</summary>
        void DrawMaps(float width)
        {
            _g.Fill(_bleed, Alpha(Dim, 0.25f));
            _g.Shadowed(new Rect(0f, 110f, width, 60f), "MAP", _g.Title, 8f, TextAnchor.MiddleCenter, Color.white);
            if (match.Mode?.Info != null)
                _g.Tracked(new Rect(0f, 172f, width, 30f), match.Mode.Info.Name.ToUpperInvariant(), _g.Hint, 5f, TextAnchor.MiddleCenter, Steel);

            int n = MapInfo.All.Count;
            float total = n * CardW + (n - 1) * CardGap;
            float s = Mathf.Min(1f, (width - 80f) / total); // narrow screens: shrink to fit
            var old = GUI.matrix;
            GUI.matrix = old * Matrix4x4.TRS(new Vector3((width - total * s) / 2f, 230f, 0f), Quaternion.identity, new Vector3(s, s, 1f));
            float glow = OpenGlow();
            for (int i = 0; i < n; i++)
            {
                var map = MapInfo.All[i];
                var card = new Rect(i * (CardW + CardGap), 0f, CardW, MapCardH);
                if (_nav.MouseMoved && Event.current.type == EventType.Repaint && card.Contains(Event.current.mousePosition))
                    _map = i; // focus follows the mouse
                bool selected = i == _map;
                _g.Panel(card, selected ? Mathf.Max(glow, GlowSettle) : glow * 0.5f);

                var head = new Rect(card.x, card.y + 22f, card.width, 44f);
                if (selected)
                    _g.Lit(head, 1f, true);
                string name = map.Name.ToUpperInvariant();
                float fit = Mathf.Min(1f, (card.width - 56f) / _g.TrackedWidth(name, _g.Item, 3.4f)); // long names shrink
                _g.Tracked(new Rect(card.x + 28f, head.y, card.width - 56f, head.height), name, _g.Item, 3.4f, TextAnchor.MiddleLeft, Color.white, fit);
                _g.Fill(new Rect(card.x + 28f, head.yMax + 8f, card.width - 56f, 1f), Alpha(Color.white, 0.14f));

                DrawMapSketch(new Rect(card.x + 28f, head.yMax + 24f, card.width - 56f, 120f), map.Sketch);
                GUI.color = _g.Faded(Body);
                GUI.Label(new Rect(card.x + 28f, head.yMax + 158f, card.width - 56f, 96f), map.Pitch, _g.BodyText);
                GUI.color = Color.white;

                float y = head.yMax + 262f;
                Fact(card, y, "SIZE", map.Size);
                Fact(card, y + 34f, "TERRAIN", map.Terrain);

                var play = new Rect(card.x, card.yMax - 78f, card.width, 56f);
                if (_g.Button(play, "PLAY", _nav.Glyph("ENTER", "A"), selected, false, true))
                {
                    _map = i;
                    ConfirmMap();
                }
                if (GUI.Button(card, GUIContent.none, GUIStyle.none)) // a click or tap anywhere else on the card picks it
                    _map = i;
            }

            if (BackButton(new Rect(total / 2f - 130f, MapCardH + 36f, 260f, 56f)))
                _front = Front.GameMode;
            GUI.matrix = old;
            HintStrip(width, "LEFT / RIGHT  MAP    ENTER  PLAY    ESC  BACK", "D-PAD  MAP    A  PLAY    B  BACK");
        }

        /// <summary>A map card's picture: its land and sea from above, with each team's home runway in its colour.</summary>
        void DrawMapSketch(Rect r, MapSketch sketch)
        {
            _g.RoundFill(r, 8f, new Color(0.05f, 0.16f, 0.24f, 0.55f)); // sea
            var land = new Color(0.55f, 0.72f, 0.5f, 0.3f);
            var rock = new Color(0.82f, 0.84f, 0.88f, 0.3f);
            var sand = new Color(0.95f, 0.84f, 0.6f, 0.3f);
            Color west = match.TeamColor(0), east = match.TeamColor(1);
            Vector2 c = r.center;
            switch (sketch)
            {
                case MapSketch.Island: // one long island north to south, split by a strait: a plateau north, peaks south
                    _g.RoundFill(new Rect(c.x - 22f, r.y + 8f, 40f, 46f), 16f, land);  // the North Plateau
                    _g.RoundFill(new Rect(c.x - 20f, c.y + 6f, 48f, 50f), 18f, land);  // the south half
                    _g.RoundFill(new Rect(c.x - 12f, c.y + 18f, 26f, 30f), 12f, rock); // the South Peaks
                    _g.Fill(new Rect(c.x - 1f, c.y - 8f, 3f, 16f), Alpha(White, 0.45f)); // Central's strip across the strait
                    Runway(new Vector2(c.x - 70f, c.y + 8f), false, west);
                    Runway(new Vector2(c.x + 76f, c.y - 8f), false, east);
                    break;

                case MapSketch.BroadReach: // land to the edges: a valley up the middle between long ridges, plains west
                    _g.RoundFill(r, 8f, land);
                    _g.RoundFill(new Rect(c.x - 64f, r.y + 8f, 18f, r.height - 16f), 9f, rock); // west ridges
                    _g.RoundFill(new Rect(c.x + 48f, r.y + 6f, 26f, r.height - 12f), 13f, rock); // east ridges
                    _g.RoundFill(new Rect(c.x - 6f, c.y - 6f, 16f, 16f), 8f, rock);              // the Central Spur
                    Runway(new Vector2(c.x + 4f, r.yMax - 18f), false, west);
                    Runway(new Vector2(c.x, r.y + 18f), false, east);
                    break;

                case MapSketch.Archipelago: // a chain of small islands, south-west to north-east, open sea either side
                    float[] sizes = { 22f, 16f, 26f, 14f, 30f, 20f };
                    for (int k = 0; k < sizes.Length; k++)
                    {
                        var at = new Vector2(r.x + 30f + k * (r.width - 60f) / (sizes.Length - 1), r.yMax - 26f - k * (r.height - 52f) / (sizes.Length - 1));
                        float d = sizes[k];
                        _g.RoundFill(new Rect(at.x - d / 2f, at.y - d / 2f, d, d), d / 2f, k % 2 == 0 ? land : rock);
                    }
                    _g.RoundFill(new Rect(c.x - 20f, c.y - 44f, 8f, 8f), 4f, rock); // the Northern Isles
                    _g.RoundFill(new Rect(c.x - 6f, c.y - 50f, 6f, 6f), 3f, rock);
                    Runway(new Vector2(c.x - 70f, r.y + 22f), true, west);
                    Runway(new Vector2(c.x + 70f, r.yMax - 22f), true, east);
                    break;

                case MapSketch.Mountains: // snow to the edges, ridges running north-west to south-east, homes in the valleys
                    _g.RoundFill(r, 8f, new Color(0.9f, 0.93f, 0.97f, 0.35f));
                    for (int k = 0; k < 4; k++) // the ridges, stepping down the card
                        _g.RoundFill(new Rect(r.x + 18f + k * 38f, r.y + 10f + k * 22f, 64f, 16f), 8f, rock);
                    Runway(new Vector2(c.x - 30f, r.yMax - 16f), false, west);
                    Runway(new Vector2(c.x + 36f, r.y + 16f), false, east);
                    break;
            }
        }

        /// <summary>A home runway on a map sketch, in its team's colour.</summary>
        void Runway(Vector2 at, bool across, Color team) =>
            _g.Fill(across ? new Rect(at.x - 12f, at.y - 2f, 24f, 4f) : new Rect(at.x - 2f, at.y - 12f, 4f, 24f), team);

        void Fact(Rect card, float y, string label, string value)
        {
            _g.Tracked(new Rect(card.x + 28f, y, card.width - 56f, 30f), label, _g.Hint, 2.4f, TextAnchor.MiddleLeft, Steel);
            _g.Tracked(new Rect(card.x + 28f, y, card.width - 56f, 30f), value, _g.Numeral, 1f, TextAnchor.MiddleRight, White, 0.7f);
        }

        /// <summary>A game mode card's picture: a simple top-down sketch in the team colours.</summary>
        void DrawModeSketch(Rect r, ModeSketch sketch)
        {
            _g.RoundFill(r, 8f, new Color(0f, 0f, 0f, 0.25f));
            Color west = match.TeamColor(0), east = match.TeamColor(1);
            switch (sketch)
            {
                case ModeSketch.Teams: // two lines of planes, nose to nose
                    Island(r);
                    for (int team = 0; team < 2; team++)
                        for (int k = 0; k < 4; k++)
                        {
                            float y = r.y + 26f + k * 24f;
                            float x = team == 0 ? r.x + 34f + (k % 2) * 16f : r.xMax - 34f - (k % 2) * 16f;
                            TinyPlane(new Vector2(x, y), team == 0 ? 90f : -90f, team == 0 ? west : east);
                        }
                    _g.Tracked(r, "VS", _g.Hint, 4f, TextAnchor.MiddleCenter, Alpha(White, 0.5f));
                    break;

                case ModeSketch.Banner: // East tows West's banner away from its empty stand, a West plane gives chase
                    Island(r);
                    BannerStand(new Vector2(r.x + 30f, r.yMax - 16f), west, false);
                    BannerStand(new Vector2(r.xMax - 30f, r.yMax - 16f), east, true);
                    var carrier = new Vector2(r.center.x + 34f, r.y + 40f); // heading home to East's stand
                    for (int d = 0; d < 6; d++) // the cable
                        _g.Fill(new Rect(carrier.x - 17f - d * 9f, carrier.y + 3f + d * 3f, 5f, 2f), Alpha(White, 0.55f));
                    _g.Fill(new Rect(carrier.x - 94f, carrier.y + 18f, 28f, 12f), west); // the banner
                    TinyPlane(carrier, 90f, east);
                    TinyPlane(carrier + new Vector2(-8f, -22f), 90f, east); // escort
                    TinyPlane(carrier + new Vector2(-114f, 50f), 90f, west); // chaser
                    break;

                case ModeSketch.Domination: // three fields A / B / C, one each and one neutral, a plane landing on B
                    Island(r);
                    string[] letters = { "A", "B", "C" };
                    Color[] owners = { west, Alpha(White, 0.45f), east };
                    for (int f = 0; f < 3; f++)
                    {
                        var c = new Vector2(r.x + r.width * (0.2f + 0.3f * f), r.center.y + (f == 1 ? -16f : 6f));
                        var field = new Rect(c.x - 22f, c.y - 22f, 44f, 44f);
                        _g.RoundFill(field, 22f, Alpha(owners[f], 0.22f));
                        _g.RoundStroke(field, 22f, 2f, owners[f]);
                        _g.Fill(new Rect(c.x - 16f, c.y + 28f, 32f, 3f), Alpha(White, 0.35f)); // its runway
                        _g.Tracked(field, letters[f], _g.Item, 0f, TextAnchor.MiddleCenter, Color.white, 0.8f);
                    }
                    TinyPlane(new Vector2(r.center.x - 40f, r.center.y + 16f), 90f, east);
                    break;

                case ModeSketch.RamRoyale: // a ring of planes of every colour, all pointing in
                    var mid = r.center;
                    float ring = r.height / 2f - 8f;
                    _g.RoundStroke(new Rect(mid.x - ring, mid.y - ring, ring * 2f, ring * 2f), ring, 2f, new Color(1f, 0.55f, 0.3f, 0.7f));
                    for (int p = 0; p < 8; p++)
                    {
                        float a = p * 45f + 20f;
                        var at = mid + (Vector2)(Quaternion.Euler(0f, 0f, a) * Vector3.up) * (ring - 16f);
                        TinyPlane(at, 180f - a, Color.HSVToRGB(p / 8f, 0.55f, 1f));
                    }
                    break;
            }
        }

        /// <summary>The faint island under a sketch.</summary>
        void Island(Rect r) =>
            _g.RoundFill(new Rect(r.x + r.width * 0.3f, r.y + r.height * 0.2f, r.width * 0.4f, r.height * 0.6f), 30f, Alpha(Color.white, 0.05f));

        /// <summary>A pole with its team's base, and the flag on it unless it has been taken.</summary>
        void BannerStand(Vector2 foot, Color team, bool flying)
        {
            _g.Fill(new Rect(foot.x - 1f, foot.y - 56f, 2f, 56f), Alpha(White, 0.7f));
            _g.Fill(new Rect(foot.x - 8f, foot.y - 2f, 16f, 3f), team);
            if (flying)
                _g.Fill(new Rect(foot.x - 27f, foot.y - 56f, 26f, 14f), team);
        }

        /// <summary>A tiny plane (fuselage, wings, tail) centred on <paramref name="at"/>, nose along <paramref name="heading"/> (0 = up, clockwise).</summary>
        void TinyPlane(Vector2 at, float heading, Color color)
        {
            var old = GUI.matrix;
            // turn about the plane's centre in the current (scaled) GUI space; RotateAroundPivot works in screen space
            GUI.matrix = old * Matrix4x4.TRS(at, Quaternion.Euler(0f, 0f, heading), Vector3.one) * Matrix4x4.Translate(-at);
            _g.Fill(new Rect(at.x - 2f, at.y - 8f, 4f, 16f), color);
            _g.Fill(new Rect(at.x - 8f, at.y - 4f, 16f, 4f), color);
            _g.Fill(new Rect(at.x - 4f, at.y + 6f, 8f, 2f), color);
            GUI.matrix = old;
        }

        bool BackButton(Rect r)
        {
            _g.Panel(r, GlowRest, false);
            return _g.Button(r, "BACK", _nav.Glyph("ESC", "B"), false, false, false, TextAnchor.MiddleCenter);
        }

        // ---------- Class select ----------

        /// <summary>Class select's cards: shorter than the in-play picker's, low on the screen, so the highlighted
        /// plane shows in the hangar above them (no dark wash either).</summary>
        const float SelectCardH = 420f;

        void DrawClassSelect(float width)
        {
            if (_highlight < 0)
                _highlight = match.SelectedClass;
            int n = match.Classes.Count;
            float cardsW = n * CardW + (n - 1) * CardGap;
            float s = Mathf.Min(1f, (width - 80f) / cardsW); // narrow screens: shrink to fit
            var old = GUI.matrix;
            float left = (width - cardsW * s) / 2f;
            GUI.matrix = old * Matrix4x4.TRS(new Vector3(left, 0f, 0f), Quaternion.identity, new Vector3(s, s, 1f));

            _g.Shadowed(new Rect(0f, 40f / s, cardsW, 60f), "CHOOSE YOUR PLANE", _g.Title, 8f, TextAnchor.MiddleCenter, Color.white);
            float top = (_height - 140f) / s - SelectCardH; // the bottom edge stays put as the cards shrink
            int picked = ClassCards(0f, top, SelectCardH, "FLY", ref _highlight, true);
            if (picked >= 0)
                match.SelectClass(picked);
            if (BackButton(new Rect(cardsW / 2f - 130f, top + SelectCardH + 18f, 260f, 56f)))
            {
                _front = Front.Map;
                match.BackToMenu();
            }
            GUI.matrix = old;
            HintStrip(width, "ARROWS  MOVE    ENTER  FLY    1 – 4  PICK    ESC  BACK", "D-PAD  MOVE    A  FLY    B  BACK");
        }

        /// <summary>The class is picked and the map scene is loading: its name and a progress bar over the dimmed hangar.</summary>
        void DrawLoading(float width)
        {
            Backdrop(width);
            var loader = match.MapLoader;
            string map = MapTitle(loader.MapName);
            var title = new Rect(0f, _height * 0.40f, width, 60f);
            _g.Shadowed(title, "LOADING", _g.Title, 8f, TextAnchor.MiddleCenter, Color.white);
            _g.Tracked(new Rect(0f, title.yMax + 6f, width, 30f), map, _g.Hint, 5f, TextAnchor.MiddleCenter, Steel);
            var bar = Centered(width, 480f, 6f, title.yMax + 56f);
            _g.RoundFill(bar, 3f, Alpha(White, 0.12f));
            float done = Mathf.Max(bar.height, bar.width * loader.Progress);
            _g.RoundFill(new Rect(bar.x, bar.y, done, bar.height), 3f, Glow);
        }

        /// <summary>A map card's name ("Map_IslandV2" → "THE ISLAND"); else the scene name spaced out ("Map_FooBar" → "FOO BAR").</summary>
        static string MapTitle(string scene)
        {
            if (string.IsNullOrEmpty(scene))
                return "";
            int card = MapInfo.IndexOf(scene);
            if (card >= 0)
                return MapInfo.All[card].Name.ToUpperInvariant();
            string name = scene.StartsWith("Map_") ? scene.Substring(4) : scene;
            var sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                    sb.Append(' ');
                sb.Append(char.ToUpperInvariant(name[i]));
            }
            return name == "Island" ? "TEST ISLAND" : sb.ToString();
        }

        /// <summary>
        /// In play: while dead, picks the class to respawn in (the timer keeps running); parked and repaired at home,
        /// swaps class on the spot. The world runs underneath.
        /// </summary>
        void DrawPicker(float width)
        {
            Backdrop(width);
            bool respawn = match.Picker == ClassPicker.Respawn;
            string title = respawn ? $"RESPAWN IN {Mathf.CeilToInt(match.RespawnTimeLeft)}" : "CHANGE PLANE";
            string hint = respawn ? (_nav.Glyph("1 – 4 OR CLICK TO PICK YOUR NEXT PLANE", "D-PAD + A TO PICK YOUR NEXT PLANE") ?? "TAP TO PICK YOUR NEXT PLANE") : $"AT {match.SwapAirfield?.DisplayName.ToUpperInvariant()}  ·  " + (_nav.Glyph("1 – 4 OR CLICK  ·  ESC OR TAB KEEP THIS ONE", "D-PAD + A  ·  B OR Y KEEP THIS ONE") ?? "TAP TO PICK");
            _g.Tracked(new Rect(0f, 110f, width, 60f), title, _g.Title, 8f, TextAnchor.MiddleCenter, Color.white);
            _g.Tracked(new Rect(0f, 176f, width, 24f), hint, _g.Hint, 3.4f, TextAnchor.MiddleCenter, Steel);
            int n = match.Classes.Count;
            float cardsW = n * CardW + (n - 1) * CardGap;
            int picked = ClassCards((width - cardsW) / 2f, 250f, CardH, respawn ? "PICK" : "SWAP", ref _pickHighlight, false);
            if (picked >= 0)
                _pickHighlight = picked;
            if (picked >= 0 && !match.MenuOpen)
                PickInPlay(picked);
            if (!respawn && !match.MenuOpen && _g.Button(new Rect(width / 2f - 130f, 250f + CardH + 36f, 260f, 56f), "KEEP", "ESC", false, false, false, TextAnchor.MiddleCenter))
                match.CloseAirfieldPicker();
            if (respawn)
                DrawSpawnFields(width, 250f + CardH + 36f);
        }

        /// <summary>
        /// Out of lives (Ram Royale): YOU'RE OUT up top, the plane being watched with &lt; &gt; to switch at the bottom, and who's
        /// still flying down the right. No backdrop: the point is to watch.
        /// </summary>
        void DrawSpectating(float width)
        {
            var survivors = match.Survivors;
            var watched = match.Spectated;
            if (match.Finishing)
            {
                // The last plane flying, a moment before the scoreboard.
                string winner = watched != null && watched.IsAlive ? $"{match.PilotName(watched).ToUpperInvariant()} WINS" : "IT'S OVER";
                _g.Shadowed(new Rect(0f, 104f, width, 60f), winner, _g.Title, 8f, TextAnchor.MiddleCenter, Color.white);
                _g.Shadowed(new Rect(0f, 166f, width, 24f), "LAST PLANE FLYING", _g.Hint, 3.4f, TextAnchor.MiddleCenter, Steel);
                return;
            }
            _g.Shadowed(new Rect(0f, 104f, width, 60f), "YOU'RE OUT", _g.Title, 8f, TextAnchor.MiddleCenter, Color.white);
            _g.Shadowed(new Rect(0f, 166f, width, 24f), "SPECTATING UNTIL THE LAST PLANE", _g.Hint, 3.4f, TextAnchor.MiddleCenter, Steel);
            var bar = new Rect(width / 2f - 300f, _height - 150f, 600f, 64f);
            _g.Panel(bar, GlowRest, false);
            string name = watched != null ? match.PilotName(watched).ToUpperInvariant() : survivors.Count > 0 ? "—" : "NOBODY LEFT";
            if (watched != null)
                _g.Fill(new Rect(bar.x + 92f, bar.center.y - 5f, 10f, 10f), match.TeamColor(watched.Team));
            _g.Tracked(new Rect(bar.x + 112f, bar.y, bar.width - 224f, bar.height), name, _g.Item, 2.4f, TextAnchor.MiddleLeft, Color.white);
            if (!match.MenuOpen && survivors.Count > 1)
            {
                if (_g.Button(new Rect(bar.x, bar.y, 76f, bar.height), "<", null, false, false, false, TextAnchor.MiddleCenter))
                    match.CycleSpectated(-1);
                if (_g.Button(new Rect(bar.xMax - 76f, bar.y, 76f, bar.height), ">", null, false, false, false, TextAnchor.MiddleCenter))
                    match.CycleSpectated(1);
            }
            string hint = _nav.Glyph("LEFT · RIGHT  WATCH SOMEONE ELSE", "LB · RB  WATCH SOMEONE ELSE");
            if (!string.IsNullOrEmpty(hint) && survivors.Count > 1)
                _g.Shadowed(new Rect(0f, bar.yMax + 8f, width, 24f), hint, _g.Hint, 3f, TextAnchor.MiddleCenter, Alpha(White, 0.75f));

            const float listW = 280f, rowH = 30f;
            var list = new Rect(width - listW - 24f, 300f, listW, 56f + survivors.Count * rowH);
            _g.Panel(list, GlowRest, false);
            _g.Tracked(new Rect(list.x + 20f, list.y + 8f, listW - 40f, 40f), "STILL FLYING", _g.Hint, 3f, TextAnchor.MiddleLeft, Steel);
            _g.Tracked(new Rect(list.x + 20f, list.y + 8f, listW - 40f, 40f), survivors.Count.ToString(), _g.Numeral, 0f, TextAnchor.MiddleRight, Color.white, 0.6f);
            for (int i = 0; i < survivors.Count; i++)
            {
                var row = new Rect(list.x, list.y + 52f + i * rowH, listW, rowH);
                bool lit = survivors[i] == watched;
                if (lit)
                    _g.Lit(row, 1f, true);
                _g.Fill(new Rect(row.x + 20f, row.center.y - 4f, 8f, 8f), match.TeamColor(survivors[i].Team));
                _g.Tracked(new Rect(row.x + 38f, row.y, listW - 58f, rowH), match.PilotName(survivors[i]).ToUpperInvariant(), _g.Hint, 1.8f,
                    TextAnchor.MiddleLeft, lit ? Color.white : Alpha(White, 0.8f));
            }
        }

        /// <summary>
        /// While dead with more than one field to come back at (home plus fields the team holds): one button per field,
        /// the one the player will respawn at lit. TAB cycles them.
        /// </summary>
        void DrawSpawnFields(float width, float top)
        {
            var fields = match.SpawnFields;
            if (fields.Count < 2)
                return;
            var chosen = match.SpawnField;
            const float buttonW = 260f, gap = 16f;
            float rowW = fields.Count * buttonW + (fields.Count - 1) * gap;
            float s = Mathf.Min(1f, (width - 80f) / rowW); // narrow screens: shrink to fit
            var old = GUI.matrix;
            GUI.matrix = old * Matrix4x4.TRS(new Vector3((width - rowW * s) / 2f, top, 0f), Quaternion.identity, new Vector3(s, s, 1f));
            _g.Tracked(new Rect(0f, 0f, rowW, 24f), "SPAWN AT  ·  TAB TO SWITCH", _g.Hint, 3.4f, TextAnchor.MiddleCenter, Steel);
            for (int i = 0; i < fields.Count; i++)
            {
                var r = new Rect(i * (buttonW + gap), 34f, buttonW, 56f);
                _g.Panel(r, fields[i] == chosen ? GlowSettle : GlowRest, false);
                string label = fields[i].IsHome ? "HOME" : fields[i].DisplayName.Replace(" Airfield", "").ToUpperInvariant();
                if (_g.Button(r, label, null, fields[i] == chosen, false, false, TextAnchor.MiddleCenter) && !match.MenuOpen)
                    match.ChooseSpawnField(fields[i]);
            }
            GUI.matrix = old;
        }

        /// <summary>Parked and repaired at home: a small clickable (and touchable) "change plane" prompt above the HUD's bottom edge.</summary>
        void DrawSwapPrompt(float width)
        {
            var r = new Rect(width / 2f - 170f, _height - 270f, 340f, 56f);
            _g.Panel(r, GlowRest, false);
            if (_g.Button(r, "CHANGE PLANE", _nav.Glyph("TAB", "Y"), false, false, false, TextAnchor.MiddleCenter))
                match.OpenAirfieldPicker();
        }

        /// <summary>
        /// One card per class (stats, loadout, ability, how many teammates fly it); the whole card is the button, and
        /// the highlighted one is lit edge to edge with its <paramref name="action"/> along the bottom. Returns the
        /// index pressed this frame, or -1. With <paramref name="confirmTwice"/> (class select), pressing another card
        /// only highlights it, so a touch shows the plane in the hangar before the second tap flies it; the mouse
        /// highlights on hover, so a click still flies straight away.
        /// </summary>
        int ClassCards(float x0, float top, float height, string action, ref int highlight, bool confirmTwice)
        {
            var classes = match.Classes;
            int n = classes.Count;
            int[] team = match.TeamComposition();
            float glow = OpenGlow();
            bool touch = _nav.Device == MenuDevice.Touch;
            int pressed = -1;
            for (int i = 0; i < n; i++)
            {
                var stats = classes[i];
                if (stats == null)
                    continue;
                var card = new Rect(x0 + i * (CardW + CardGap), top, CardW, height);
                if (confirmTwice)
                    HoverFocus(card, i, ref highlight);
                bool selected = i == highlight;
                _g.Panel(card, selected ? Mathf.Max(glow, GlowSettle) : glow * 0.5f);
                if (selected)
                {
                    _g.Lit(card, 1f, false);
                    _g.RoundStroke(card, Radius, 2f, Alpha(Color.white, 0.85f));
                }
                else if (!touch && card.Contains(Event.current.mousePosition))
                    _g.RoundStroke(card, Radius, 1f, Alpha(Color.white, 0.3f));

                var head = new Rect(card.x, card.y + 22f, card.width, 44f);
                if (selected)
                    _g.Lit(head, 1f, true);
                _g.Fill(new Rect(card.x + 28f, head.y + 17f, 10f, 10f), stats.bodyColor);
                _g.Tracked(new Rect(card.x + 50f, head.y, card.width - 100f, head.height), stats.displayName.ToUpperInvariant(), _g.Item, 2.8f,
                    TextAnchor.MiddleLeft, selected ? Color.white : Alpha(White, 0.88f));
                _g.Kbd(new Rect(card.xMax - 28f, head.y, 0f, head.height), (i + 1).ToString());
                _g.Fill(new Rect(card.x + 28f, head.yMax + 8f, card.width - 56f, 1f), Alpha(Color.white, 0.14f));

                GUI.color = _g.Faded(Body);
                GUI.Label(new Rect(card.x + 28f, head.yMax + 22f, card.width - 56f, 250f), Describe(stats), _g.BodyText);
                GUI.color = Color.white;

                int mates = i < team.Length ? team[i] : 0;
                _g.Tracked(new Rect(card.x + 28f, card.yMax - 124f, card.width - 56f, 30f), "ON YOUR TEAM", _g.Hint, 2.4f, TextAnchor.MiddleLeft, Steel);
                _g.Tracked(new Rect(card.x + 28f, card.yMax - 124f, card.width - 56f, 30f), mates.ToString(), _g.Numeral, 0f, TextAnchor.MiddleRight,
                    mates == 0 ? Alpha(White, 0.5f) : White, 0.75f);

                if (selected)
                {
                    var foot = new Rect(card.x, card.yMax - 78f, card.width, 56f);
                    _g.Fill(new Rect(foot.x + 28f, foot.y, foot.width - 56f, 1f), Alpha(Color.white, 0.14f));
                    string label = confirmTwice && touch ? $"TAP AGAIN TO {action}" : action;
                    _g.Tracked(foot, label, _g.Item, 3.0f, TextAnchor.MiddleCenter, Color.white);
                    string key = _nav.Glyph("ENTER", "A");
                    if (key != null)
                        _g.Kbd(new Rect(foot.xMax - 20f, foot.y, 0f, foot.height), key);
                }

                if (GUI.Button(card, GUIContent.none, GUIStyle.none))
                {
                    if (confirmTwice && !selected)
                        highlight = i;
                    else
                        pressed = i;
                }
            }
            return pressed;
        }

        static string Describe(FlightStats s)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Speed   {s.minSpeed * 3.6f:0} – {s.maxSpeed * 3.6f:0} km/h");
            sb.AppendLine($"Turn      {s.pitchRate:0}°/s pitch, {s.rollRate:0}°/s roll");
            if (s.durability != null)
                sb.AppendLine($"Body     {s.durability.body:0} HP");
            sb.AppendLine();
            sb.AppendLine("Guns");
            if (s.rockets != null) sb.AppendLine("Rockets");
            if (s.missiles != null) sb.AppendLine("Homing missiles");
            if (s.bombs != null) sb.AppendLine("Bombs");
            if (s.ability != null)
            {
                sb.AppendLine();
                sb.AppendLine($"Ability: {s.ability.displayName}");
            }
            return sb.ToString();
        }

        // ---------- Countdown + in play ----------

        void DrawCountdown(float width)
        {
            if (match.InIntro)
                return; // the flyover plays clean, then the 3-2-1
            int n = Mathf.CeilToInt(match.TimeLeft);
            var big = new Rect(0f, _height * 0.33f, width, 190f);
            string text = n > 0 ? n.ToString() : "GO";
            // faint halo: the guide keeps glows low and edge-only, so just a ring of offset copies
            foreach (var o in new[] { new Vector2(-3, 0), new Vector2(3, 0), new Vector2(0, -3), new Vector2(0, 3) })
                _g.Tracked(new Rect(big.x + o.x, big.y + o.y, big.width, big.height), text, _g.Huge, 10f, TextAnchor.MiddleCenter, Alpha(Glow, 0.10f));
            _g.Tracked(big, text, _g.Huge, 10f, TextAnchor.MiddleCenter, Color.white);
            _g.Tracked(new Rect(0f, big.yMax + 4f, width, 30f), "GET READY", _g.Hint, 5f, TextAnchor.MiddleCenter, Steel);
        }

        void DrawScoreBar(float width)
        {
            var bar = new Rect(width / 2f - 240f, 16f, 480f, 64f);
            _g.Panel(bar, GlowRest, false);
            if ((match.Mode.Widgets & MatchWidgets.TeamScores) != 0)
            {
                DrawTeamScore(new Rect(bar.x + 22f, bar.y, 150f, bar.height), 0, TextAnchor.MiddleLeft);
                DrawTeamScore(new Rect(bar.xMax - 172f, bar.y, 150f, bar.height), 1, TextAnchor.MiddleRight);
            }
            if ((match.Mode.Widgets & MatchWidgets.PlanesLeft) != 0)
            {
                var left = new Rect(bar.x + 22f, bar.y, 150f, bar.height);
                int flying = match.Survivors.Count + (match.Player != null && match.Player.IsAlive && !match.IsSpectating ? 1 : 0);
                _g.Tracked(new Rect(left.x, left.y - 12f, left.width, left.height), "PLANES LEFT", _g.Hint, 3f, TextAnchor.MiddleLeft, Steel);
                _g.Tracked(new Rect(left.x, left.y + 10f, left.width, left.height), HudText.PlanesLeft(flying, match.TeamCount), _g.Numeral, 1f,
                    TextAnchor.MiddleLeft, Color.white);
            }
            float t = match.Phase == MatchPhase.Countdown ? match.MatchLength : match.TimeLeft;
            bool pulse = match.Phase == MatchPhase.Playing && t <= 30f && GameSettings.Blink(Time.unscaledTime, 1f, 0.5f);
            _g.Tracked(new Rect(bar.x + 170f, bar.y, 140f, bar.height), Clock(t), _g.Numeral, 1.5f, TextAnchor.MiddleCenter,
                pulse ? Glow : Color.white);
        }

        void DrawTeamScore(Rect r, int team, TextAnchor anchor)
        {
            // team name in its colour (the one functional use of colour on the glass), score in white
            _g.Tracked(new Rect(r.x, r.y - 12f, r.width, r.height), match.TeamName(team).ToUpperInvariant(), _g.Hint, 3f, anchor, match.TeamColor(team));
            _g.Tracked(new Rect(r.x, r.y + 10f, r.width, r.height), match.Score.TeamScore(team).ToString(), _g.Numeral, 1f, anchor, Color.white);
        }

        static string Clock(float seconds)
        {
            int s = Mathf.CeilToInt(Mathf.Max(0f, seconds));
            return $"{s / 60}:{s % 60:00}";
        }

        /// <summary>Touch screens get a ☰ button (top right, above the kill feed): there's no Esc.</summary>
        bool ShowMenuButton => Application.isMobilePlatform || Touchscreen.current != null || _nav.Device == MenuDevice.Touch;

        void DrawMenuButton(float width)
        {
            var r = new Rect(width - 96f, 196f, 72f, 64f);
            if (IconButton(new Rect(r.x + 4f, r.y, 64f, 64f), false, DrawBurger))
                OpenMenu();
        }

        void DrawBurger(Rect r, Color c)
        {
            for (int i = -1; i <= 1; i++)
                _g.RoundFill(new Rect(r.center.x - 13f, r.center.y + i * 8f - 1.5f, 26f, 3f), 1.5f, c);
        }

        // ---------- In-match menu ----------

        /// <summary>
        /// Esc / Start / ☰ in play: RESUME, SETTINGS, LEAVE MATCH (press twice), and the live scoreboard beside it.
        /// The match keeps running behind it.
        /// </summary>
        void DrawInMatchMenu(float width)
        {
            _g.Fill(_bleed, Alpha(Dim, 0.3f));
            // Below the minimap and score bar, above the instrument cluster.
            const float panelW = 460f, tableW = 1100f, gap = 28f;
            float total = panelW + gap + tableW;
            float s = Mathf.Min(1f, (width - 60f) / total);
            var old = GUI.matrix;
            float left = (width - total * s) / 2f;
            GUI.matrix = old * Matrix4x4.TRS(new Vector3(left, 300f, 0f), Quaternion.identity, new Vector3(s, s, 1f));

            var panel = new Rect(0f, 0f, panelW, 96f + 3f * 56f + 24f + 70f);
            _g.Panel(panel, OpenGlow());
            _g.Header(panel, "MATCH", match.Phase == MatchPhase.Countdown ? "STARTING" : $"{Clock(match.TimeLeft)} LEFT");
            string[] labels = { "RESUME", "SETTINGS", _leaveArmed ? "LEAVE? TEAM PLAYS ON WITH A BOT" : "LEAVE MATCH" };
            for (int i = 0; i < labels.Length; i++)
            {
                var row = new Rect(panel.x, panel.y + 96f + i * 56f, panel.width, 56f);
                HoverFocus(row, i, ref _focus);
                if (_g.Button(row, labels[i], i == MenuLeave && _leaveArmed ? _nav.Glyph("ENTER", "A") : null, i == _focus, false, i > 0))
                    ActivateMenu(i);
            }
            _g.Foot(panel, "THE MATCH KEEPS RUNNING", _nav.Glyph("ESC  RESUME", "B  RESUME") ?? "");

            var table = new Rect(panelW + gap, 0f, tableW, 96f + 8f * 42f + 40f);
            _g.Panel(table, GlowRest);
            string line = match.Mode.ResultLine(match.Score, match.TeamName);
            _g.Header(table, "SCOREBOARD", line.ToUpperInvariant());
            DrawPilotTables(table, table.y + 90f);
            GUI.matrix = old;
        }

        // ---------- Scoreboard ----------

        void DrawScoreboard(float width)
        {
            Backdrop(width);
            var panel = Centered(width, 1100f, 860f, 110f);
            _g.Panel(panel, OpenGlow());

            int winner = match.Winner;
            string result = winner == MatchScore.Draw ? "DRAW" : winner == match.PlayerTeam ? "VICTORY" : "DEFEAT";
            _g.Header(panel, result, "FINAL SCORE");
            string line = match.Mode.ResultLine(match.Score, match.TeamName);
            _g.Tracked(new Rect(panel.x, panel.y + 100f, panel.width, 44f), line.ToUpperInvariant(), _g.Numeral, 3f, TextAnchor.MiddleCenter, Color.white);
            DrawPilotTables(panel, panel.y + 170f);

            var buttons = ScoreboardButtons();
            const float buttonGap = 20f;
            float buttonW = buttons.Length == 3 ? 340f : 380f;
            float buttonX = panel.center.x - (buttons.Length * buttonW + (buttons.Length - 1) * buttonGap) / 2f;
            for (int i = 0; i < buttons.Length; i++)
            {
                int b = buttons[i];
                var r = new Rect(buttonX + i * (buttonW + buttonGap), panel.yMax - 112f, buttonW, 56f);
                HoverFocus(r, b, ref _focus);
                bool focused = b == _focus || (b == ScorePlayAgain && Array.IndexOf(buttons, _focus) < 0);
                string label = b switch { ScoreMenu => "MAIN MENU", ScoreDouble => DoubleLabel(), _ => "PLAY AGAIN" };
                string glyph = b switch { ScoreMenu => _nav.Glyph("ESC", "B"), ScoreDouble => null, _ => _nav.Glyph("ENTER", "A") };
                bool dim = b == ScoreDouble && !match.CoinDouble.CanWatch(Profile.RewardedAds.Backend);
                if (_g.Button(r, label, glyph, focused, dim, false, TextAnchor.MiddleCenter))
                    PressScoreboard(b);
            }
            if (match.Payout is { } payout)
                DrawCoinBreakdown(panel, panel.y + 580f, payout, winner);
            if (match.Xp is { } xp)
                DrawXpBar(new Rect(panel.x + 36f, panel.y + 714f, panel.width - 72f, 22f), xp);
            string unlocked = match.UnlockedSkin != null ? $"NEW SKIN: {match.UnlockedSkin.displayName.ToUpperInvariant()}" : "";
            _g.Foot(panel, match.Mode.WinRule, unlocked);
        }

        /// <summary>
        /// The coins this match paid, as a sum across the scoreboard under the pilot tables: MATCH + SCORE + WIN BONUS =
        /// TOTAL, each with a caption (the player's points under SCORE, the coin balance under TOTAL).
        /// </summary>
        void DrawCoinBreakdown(Rect panel, float top, Profile.CoinPayout payout, int winner)
        {
            _g.Fill(new Rect(panel.x + 36f, top - 12f, panel.width - 72f, 1f), Alpha(Color.white, 0.1f));
            int points = match.Score.Get(match.Player)?.Points ?? 0;
            string winCaption = payout.Win > 0 ? "VICTORY" : winner == MatchScore.Draw ? "DRAW" : "NO WIN";
            var offer = match.CoinDouble;
            bool doubled = offer != null && offer.Current == Profile.DoubleCoinsOffer.State.Doubled;
            int sum = offer != null ? offer.Total : payout.Total;
            (string label, int coins, string caption)[] cells =
            {
                ("MATCH", payout.Base, "FINISHED"),
                ("SCORE", payout.Score, $"{Mathf.Max(0, points):#,0} PTS"),
                ("WIN BONUS", payout.Win, winCaption),
                (doubled ? "COINS �2" : "COINS", sum, $"{(doubled ? "AD DOUBLED � " : "")}{Profile.PlayerProfile.Current.Coins:#,0} NOW"),
            };
            const float cellW = 180f, gap = 52f;
            float x = panel.center.x - (cells.Length * cellW + (cells.Length - 1) * gap) / 2f;
            for (int i = 0; i < cells.Length; i++)
            {
                var (label, coins, caption) = cells[i];
                bool total = i == cells.Length - 1;
                var cell = new Rect(x + i * (cellW + gap), top, cellW, 120f);
                if (total)
                    _g.Lit(cell, 1f, true);
                _g.Tracked(new Rect(cell.x, cell.y + 10f, cellW, 24f), label, _g.Hint, 3f, TextAnchor.MiddleCenter, total ? White : Steel);
                var value = coins > 0 || total ? Color.white : Alpha(White, 0.35f);
                _g.Tracked(new Rect(cell.x, cell.y + 36f, cellW, 48f), $"+{coins:#,0}", _g.Numeral, 0f, TextAnchor.MiddleCenter, value, 0.9f);
                _g.Tracked(new Rect(cell.x, cell.y + 86f, cellW, 24f), caption, _g.Hint, 1.8f, TextAnchor.MiddleCenter, Alpha(Steel, 0.85f));
                if (i > 0)
                    _g.Tracked(new Rect(cell.x - gap, cell.y + 36f, gap, 48f), total ? "=" : "+", _g.Numeral, 0f, TextAnchor.MiddleCenter,
                        Alpha(Steel, 0.7f), 0.7f);
            }
        }

        /// <summary>
        /// The player's level and the XP this match gave, as one row under the coin sum: LEVEL n on the left (LEVEL UP n
        /// and the level-up coins when it brought one), a bar through the level the player is now in, and +XP · into / of
        /// on the right.
        /// </summary>
        void DrawXpBar(Rect row, Profile.XpAward xp)
        {
            var rates = Profile.LevelRates.Current;
            var (into, of) = rates.Progress(Profile.PlayerProfile.Current.Xp);
            bool up = xp.LevelsGained > 0;
            const float labelW = 300f;
            string level = up ? $"LEVEL UP  {xp.LevelAfter}  ·  +{xp.LevelCoins:#,0} COINS" : $"LEVEL {xp.LevelAfter}";
            _g.Tracked(new Rect(row.x, row.y, labelW, row.height), level, _g.Hint, 2.4f, TextAnchor.MiddleLeft, up ? Color.white : Steel);
            _g.Tracked(new Rect(row.xMax - labelW, row.y, labelW, row.height), $"+{xp.Total:#,0} XP  ·  {into:#,0} / {of:#,0}", _g.Hint, 2f,
                TextAnchor.MiddleRight, Steel);
            var track = new Rect(row.x + labelW + 16f, row.center.y - 3f, row.width - 2f * (labelW + 16f), 6f);
            _g.Fill(track, Alpha(White, 0.12f));
            // this match's share of the bar in white, what was there before in steel (all of it new after a level-up)
            float now = of > 0 ? Mathf.Clamp01((float)into / of) : 0f;
            float before = up ? 0f : Mathf.Clamp01((float)(into - xp.Total) / Mathf.Max(1f, of));
            if (before > 0f)
                _g.Fill(new Rect(track.x, track.y, track.width * before, track.height), Alpha(Steel, 0.9f));
            if (now > before)
                _g.Fill(new Rect(track.x + track.width * before, track.y, track.width * (now - before), track.height), Color.white);
        }

        /// <summary>
        /// Lays <paramref name="columns"/> out from the right edge of <paramref name="row"/> (16 px in), drawing each
        /// one's text. Returns the width left for the name, which starts 16 px in from the left.
        /// </summary>
        static float DrawColumns(Rect row, IReadOnlyList<ScoreColumn> columns, Func<ScoreColumn, string> text, Action<ScoreColumn, Rect, string> draw)
        {
            float right = row.xMax - 16f;
            for (int i = columns.Count - 1; i >= 0; i--)
            {
                var c = columns[i];
                draw(c, new Rect(right - c.Width, row.y, c.Width, row.height), text(c));
                right -= c.Width + c.Gap;
            }
            return right - row.x - 10f;
        }

        /// <summary>
        /// Both teams' pilots side by side (the mode's columns, best first), from <paramref name="top"/> down. Free for all:
        /// one ranking, the first 8 on the left and the next 8 on the right, each name with its pilot colour.
        /// </summary>
        void DrawPilotTables(Rect panel, float top)
        {
            var mode = match.Mode;
            float colW = (panel.width - 72f - 40f) / 2f;
            if (mode.IsFreeForAll)
            {
                var all = new List<PilotScore>(match.Score.Pilots);
                all.Sort(mode.CompareForScoreboard);
                for (int side = 0; side < 2; side++)
                {
                    var pilots = all.GetRange(Mathf.Min(all.Count, side * 8), Mathf.Clamp(all.Count - side * 8, 0, 8));
                    DrawPilotTable(panel.x + 36f + side * (colW + 40f), top, colW, side == 0 ? "PILOTS" : "", Steel, pilots, side * 8);
                }
                return;
            }
            for (int team = 0; team < 2; team++)
            {
                var pilots = new List<PilotScore>();
                foreach (var p in match.Score.Pilots)
                    if (p.Team == team)
                        pilots.Add(p);
                pilots.Sort(mode.CompareForScoreboard);
                DrawPilotTable(panel.x + 36f + team * (colW + 40f), top, colW, match.TeamName(team).ToUpperInvariant(), match.TeamColor(team), pilots, -1);
            }
        }

        /// <summary>
        /// One column of the scoreboard: a header (<paramref name="title"/> in <paramref name="titleColor"/>) and up to 8
        /// pilots in the order given. With <paramref name="rankFrom"/> ≥ 0 (free for all), each row starts with its place
        /// and a dot in the pilot's colour.
        /// </summary>
        void DrawPilotTable(float x, float top, float colW, string title, Color titleColor, List<PilotScore> pilots, int rankFrom)
        {
            var columns = match.Mode.Columns;
            var head = new Rect(x, top, colW, 34f);
            float nameW = DrawColumns(head, columns, c => c.Header, (_, r, text) =>
                _g.Tracked(r, text, _g.Hint, 3.6f, TextAnchor.MiddleRight, Steel));
            _g.Tracked(new Rect(head.x + 16f, head.y, nameW, head.height), title, _g.Hint, 3.6f, TextAnchor.MiddleLeft, titleColor);
            _g.Fill(new Rect(x, head.yMax, colW, 1f), Alpha(Color.white, 0.14f));

            float y = head.yMax + 2f;
            for (int i = 0; i < pilots.Count; i++)
            {
                if (y > head.yMax + 8f * 42f)
                    break;
                var p = pilots[i];
                bool you = p.Name == "You";
                var row = new Rect(x, y, colW, 42f);
                if (you)
                    _g.Lit(row, 1f, true);
                var tint = you ? Color.white : Alpha(White, 0.88f);
                float rowNameW = DrawColumns(row, columns, c => c.Value(p), (c, r, text) =>
                    _g.Tracked(r, text, _g.Numeral, 0f, TextAnchor.MiddleRight, Alpha(tint, c.Alpha), 0.75f));
                float nameX = row.x + 16f;
                if (rankFrom >= 0)
                {
                    _g.Tracked(new Rect(nameX, row.y, 30f, row.height), (rankFrom + i + 1).ToString(), _g.Numeral, 0f, TextAnchor.MiddleRight,
                        Alpha(tint, 0.6f), 0.6f);
                    _g.Fill(new Rect(nameX + 40f, row.center.y - 4f, 8f, 8f), match.TeamColor(p.Team));
                    nameX += 58f;
                }
                _g.Tracked(new Rect(nameX, row.y, rowNameW - (nameX - row.x - 16f), row.height), p.Name.ToUpperInvariant(), _g.Hint, 1.8f,
                    TextAnchor.MiddleLeft, tint, 1f);
                y += 42f;
                _g.Fill(new Rect(x, y - 1f, colW, 1f), Alpha(Color.white, 0.05f));
            }
        }
    }
}
