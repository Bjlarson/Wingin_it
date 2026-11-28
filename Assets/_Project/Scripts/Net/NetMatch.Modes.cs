using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Bots;
using WingingIt.Flight;
using WingingIt.Match;
using WingingIt.World;

namespace WingingIt.Net
{
    /// <summary>
    /// The modes' own worlds in a network match. On the server, in play, the mode's world runs as offline: Capture the
    /// Banner's <see cref="BannerWorld"/> (stands, towed banners, the carrier's drag) and Airfield Domination's
    /// <see cref="DominationWorld"/> (capture fields, their defenses, handing captured fields over), fed with the
    /// server's planes and scoring into its score. Each is sent to the clients: a <see cref="BannerSync"/> on every banner
    /// event and once a second, a <see cref="FieldSync"/> four times a second and on every capture. Teams' radar stations
    /// (<see cref="RadarWorld"/>) run alongside, sent as a <see cref="RadarSync"/> on the fields' timing. A client keeps its own
    /// copy of the world, never ticked: its board is set from the server's and the server's events are played into it,
    /// so the HUD, the bots' plans (<see cref="BannerWorld.Active"/>, <see cref="DominationWorld.Active"/>) and the
    /// airfields' owners read the same as offline. Both go back as built at the next warmup.
    /// </summary>
    public partial class NetMatch
    {
        const string BannerMessage = "WingingIt.Banners";
        const string FieldMessage = "WingingIt.Fields";
        const string RadarMessage = "WingingIt.Radar";

        [Tooltip("Seconds between banner syncs while nothing happens to the banners.")]
        [SerializeField, Min(0.1f)] float bannerInterval = 1f;
        [Tooltip("Seconds between capture field syncs (capture progress moves smoothly).")]
        [SerializeField, Min(0.05f)] float fieldInterval = 0.25f;

        BannerWorld _banners;
        DominationWorld _fields;
        RadarWorld _radar;
        readonly List<BannerEvent> _bannerEvents = new();
        readonly List<FieldCapture> _fieldCaptures = new();
        readonly List<FieldCapture> _radarCaptures = new();
        readonly List<float> _gunHealth = new();
        float _nextBanners, _nextFields, _nextRadar;
        bool _bannersDirty;
        PlaneController _spectated;

        /// <summary>The banners of the match in play (the server's, or this client's copy), or null.</summary>
        public BannerWorld Banners => _banners;
        /// <summary>The capture fields of the match in play (the server's, or this client's copy), or null.</summary>
        public DominationWorld Fields => _fields;
        /// <summary>The radar stations of the match in play (the server's, or this client's copy), or null.</summary>
        public RadarWorld Radar => _radar;
        /// <summary>Banner and field syncs this client has taken in, for the test logs.</summary>
        public int ModeSyncs { get; private set; }
        /// <summary>The plane this pilot watches while out of lives, or null.</summary>
        public PlaneController Spectating => _spectated;

        // ---- Server ----

        /// <summary>Play starts: the mode's world, fresh (every banner home, every capture field neutral with its defenses up).</summary>
        void StartModeWorld()
        {
            EndModeWorld();
            if (_mode is BannerMode banner)
                UseBanners(BannerWorld.Create(banner, _teams));
            else if (_mode.CaptureFields is { } domination)
                UseFields(DominationWorld.Create(domination));
            if (_mode.RadarStations is { } radar)
                UseRadar(RadarWorld.Create(radar));
            if (_mode.SupplyDrops is { } supplies)
                UseSupplies(SupplyWorld.Create(supplies));
            if (_banners != null || _fields != null || _radar != null || _supplies != null)
                Debug.Log($"[Net] mode: {ModeText()}");
            _nextBanners = _nextFields = _nextRadar = 0f;
        }

        void UseBanners(BannerWorld world)
        {
            _banners = world;
            if (world != null)
                world.EventApplied += OnBannerEvent;
        }

        void UseFields(DominationWorld world)
        {
            _fields = world;
            if (world != null)
                world.Captured += OnFieldCaptured;
        }

        void UseRadar(RadarWorld world)
        {
            _radar = world;
            if (world != null)
                world.Captured += OnRadarCaptured;
        }

        /// <summary>The banners, capture fields and radar stations as built again (every peer, at each warmup).</summary>
        void EndModeWorld()
        {
            _banners?.Dispose();
            _banners = null;
            _fields?.Dispose();
            _fields = null;
            _radar?.Dispose();
            _radar = null;
            _bannerEvents.Clear();
            _fieldCaptures.Clear();
            _radarCaptures.Clear();
            EndSupplies();
        }

        void TickModeWorld(float dt)
        {
            _banners?.Tick(_score, dt);
            _fields?.Tick(_score, dt);
            _radar?.Tick(_score, dt);
            _supplies?.Tick(_score, dt);
        }

        /// <summary>A client's copy of the mode's world between syncs: the supply crates keep coming down.</summary>
        void TickModeClient(float dt) => _supplies?.TickPictures(dt);

        void ServerCarrierDown(PlaneController plane) => _banners?.CarrierDown(plane);

        void OnBannerEvent(BannerEvent e)
        {
            Debug.Log($"[Net] banner: {DescribeBanner(e)}");
            if (!_serving)
                return;
            _bannerEvents.Add(e);
            _bannersDirty = true;
            if (e.Kind == BannerEventKind.Captured)
                _dirty = true; // the score moved
        }

        void OnFieldCaptured(FieldCapture c)
        {
            var names = new List<string>();
            foreach (var pilot in c.Pilots)
                if (NetworkPlane.Of(pilot as PlaneController) is { } net)
                    names.Add(net.PilotName);
            string field = _fields != null && c.Field < _fields.Fields.Count ? _fields.Fields[c.Field].DisplayName : $"Field {c.Field}";
            Debug.Log($"[Net] field: {field} captured by {NetMatchView.TeamName(c.Team)}"
                + $"{(c.OldOwner >= 0 ? $" from {NetMatchView.TeamName(c.OldOwner)}" : "")}{(names.Count > 0 ? $" ({string.Join(", ", names)})" : "")}");
            if (!_serving)
                return;
            _fieldCaptures.Add(c);
            _nextFields = 0f; // send it now
            _dirty = true;
        }

        void OnRadarCaptured(FieldCapture c)
        {
            var names = new List<string>();
            foreach (var pilot in c.Pilots)
                if (NetworkPlane.Of(pilot as PlaneController) is { } net)
                    names.Add(net.PilotName);
            string station = _radar != null && c.Field < _radar.Stations.Count ? _radar.Stations[c.Field].DisplayName : $"Radar {c.Field}";
            Debug.Log($"[Net] radar: {station} captured by {NetMatchView.TeamName(c.Team)}"
                + $"{(c.OldOwner >= 0 ? $" from {NetMatchView.TeamName(c.OldOwner)}" : "")}{(names.Count > 0 ? $" ({string.Join(", ", names)})" : "")}");
            if (!_serving)
                return;
            _radarCaptures.Add(c);
            _nextRadar = 0f; // send it now
            _dirty = true;
        }

        /// <summary>Sends the mode's world when it's due: the banners on every event and once a second, the fields 4 times a second.</summary>
        void SendModeState()
        {
            if (_banners != null && (_bannersDirty || Time.time >= _nextBanners))
            {
                _bannersDirty = false;
                _nextBanners = Time.time + bannerInterval;
                Send(BannerMessage, BannerSyncNow());
                _bannerEvents.Clear();
            }
            if (_fields != null && Time.time >= _nextFields)
            {
                _nextFields = Time.time + fieldInterval;
                Send(FieldMessage, FieldSyncNow());
                _fieldCaptures.Clear();
            }
            if (_radar != null && Time.time >= _nextRadar)
            {
                _nextRadar = Time.time + fieldInterval;
                Send(RadarMessage, RadarSyncNow());
                _radarCaptures.Clear();
            }
            SendSupplies();
        }

        static ulong IdOf(object pilot) =>
            pilot is PlaneController plane && NetworkPlane.Of(plane) is { } net ? net.NetworkObjectId : 0;

        BannerSync BannerSyncNow()
        {
            var board = _banners.Board;
            var lines = new BannerLine[board.TeamCount];
            for (int t = 0; t < lines.Length; t++)
            {
                var b = board.Get(t);
                lines[t] = new BannerLine
                {
                    State = b.State,
                    Carrier = IdOf(b.Carrier),
                    CarrierTeam = (sbyte)b.CarrierTeam,
                    Drop = b.DropPosition,
                    ReturnLeft = b.ReturnLeft,
                    Captures = (byte)Mathf.Clamp(board.Captures(t), 0, 255),
                };
            }
            var events = new BannerNotice[_bannerEvents.Count];
            for (int i = 0; i < events.Length; i++)
            {
                var e = _bannerEvents[i];
                events[i] = new BannerNotice { Kind = e.Kind, Banner = (byte)e.BannerTeam, Pilot = IdOf(e.Pilot), PilotTeam = (sbyte)e.PilotTeam };
            }
            return new BannerSync { Banners = lines, Events = events };
        }

        FieldSync FieldSyncNow()
        {
            var board = _fields.Board;
            var lines = new FieldLine[board.FieldCount];
            for (int i = 0; i < lines.Length; i++)
            {
                var f = board.Get(i);
                var defenses = _fields.Defenses(i);
                var guns = new byte[defenses.AAGuns.Count];
                for (int g = 0; g < guns.Length; g++)
                    guns[g] = defenses.AAGuns[g] != null && defenses.AAGuns[g].TryGetComponent<GroundTarget>(out var body)
                        ? FieldLine.PackHealth(body.NormalizedHealth) : (byte)255;
                lines[i] = new FieldLine
                {
                    Owner = (sbyte)f.Owner,
                    Capturing = (sbyte)f.CapturingTeam,
                    Progress = (byte)Mathf.Clamp(Mathf.RoundToInt(f.Progress * 255f), 0, 255),
                    Contested = f.Contested,
                    Tower = defenses.Tower != null ? FieldLine.PackHealth(defenses.Tower.NormalizedHealth) : (byte)255,
                    Guns = guns,
                };
            }
            var mode = _fields.Mode;
            return new FieldSync { Fields = lines, HoldingAll = (sbyte)mode.HoldingAll, HoldingAllTime = mode.HoldingAllTime, Captures = Notices(_fieldCaptures) };
        }

        RadarSync RadarSyncNow()
        {
            var board = _radar.Board;
            var lines = new RadarLine[board.FieldCount];
            for (int i = 0; i < lines.Length; i++)
            {
                var f = board.Get(i);
                lines[i] = new RadarLine
                {
                    Owner = (sbyte)f.Owner,
                    Capturing = (sbyte)f.CapturingTeam,
                    Progress = (byte)Mathf.Clamp(Mathf.RoundToInt(f.Progress * 255f), 0, 255),
                    Contested = f.Contested,
                };
            }
            return new RadarSync { Stations = lines, Captures = Notices(_radarCaptures) };
        }

        /// <summary>The captures since the last sync, with each capturing pilot's network id.</summary>
        static FieldNotice[] Notices(List<FieldCapture> captures)
        {
            var notices = new FieldNotice[captures.Count];
            for (int i = 0; i < notices.Length; i++)
            {
                var c = captures[i];
                var pilots = new ulong[c.Pilots.Count];
                for (int p = 0; p < pilots.Length; p++)
                    pilots[p] = IdOf(c.Pilots[p]);
                notices[i] = new FieldNotice { Field = (byte)c.Field, Team = (sbyte)c.Team, OldOwner = (sbyte)c.OldOwner, Pilots = pilots };
            }
            return notices;
        }

        // ---- Client ----

        void BeginModeClient()
        {
            var messages = _net.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(BannerMessage, (_, reader) =>
            {
                reader.ReadNetworkSerializable(out BannerSync sync);
                ApplyBanners(sync);
            });
            messages.RegisterNamedMessageHandler(FieldMessage, (_, reader) =>
            {
                reader.ReadNetworkSerializable(out FieldSync sync);
                ApplyFields(sync);
            });
            messages.RegisterNamedMessageHandler(RadarMessage, (_, reader) =>
            {
                reader.ReadNetworkSerializable(out RadarSync sync);
                ApplyRadar(sync);
            });
            messages.RegisterNamedMessageHandler(SupplyMessage, (_, reader) =>
            {
                reader.ReadNetworkSerializable(out SupplySync sync);
                ApplySupplies(sync);
            });
        }

        /// <summary>A sync belongs to the match in play (or just ended); one arriving before the first match state waits for the next.</summary>
        bool InPlay => View.HasState && View.Phase is MatchPhase.Playing or MatchPhase.Ended;

        PlaneController PlaneOf(ulong id) =>
            id != 0 && _net.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj.TryGetComponent(out NetworkPlane net) ? net.Plane : null;

        void ApplyBanners(in BannerSync sync)
        {
            if (!InPlay || _session.GameMode is not BannerMode banner)
                return;
            if (_banners == null)
                UseBanners(BannerWorld.Create(banner, _session.TeamCount));
            if (_banners == null || sync.Banners == null)
                return;
            ModeSyncs++;
            var board = _banners.Board;
            for (int t = 0; t < sync.Banners.Length && t < board.TeamCount; t++)
            {
                var b = sync.Banners[t];
                board.SetServer(t, b.State, PlaneOf(b.Carrier), b.CarrierTeam, b.Drop, b.ReturnLeft, b.Captures);
            }
            var events = new List<BannerEvent>(sync.Events?.Length ?? 0);
            if (sync.Events != null)
                foreach (var e in sync.Events)
                    events.Add(new BannerEvent(e.Kind, e.Banner, PlaneOf(e.Pilot), e.PilotTeam));
            _banners.ApplyServer(events);
        }

        void ApplyFields(in FieldSync sync)
        {
            if (!InPlay || _session.GameMode.CaptureFields is not { } domination)
                return;
            if (_fields == null)
                UseFields(DominationWorld.Create(domination));
            if (_fields == null || sync.Fields == null)
                return;
            ModeSyncs++;
            if (sync.Captures != null)
                foreach (var c in sync.Captures)
                {
                    if (c.Field >= _fields.Board.FieldCount)
                        continue;
                    var pilots = new List<object>();
                    if (c.Pilots != null)
                        foreach (ulong id in c.Pilots)
                            if (PlaneOf(id) is { } plane)
                                pilots.Add(plane);
                    _fields.ApplyServerCapture(new FieldCapture(c.Field, c.Team, c.OldOwner, pilots));
                }
            for (int i = 0; i < sync.Fields.Length && i < _fields.Board.FieldCount; i++)
            {
                var f = sync.Fields[i];
                _gunHealth.Clear();
                if (f.Guns != null)
                    foreach (byte g in f.Guns)
                        _gunHealth.Add(g / 255f);
                _fields.SetServerField(i, f.Owner, f.Capturing, f.Progress / 255f, f.Contested, f.Tower / 255f, _gunHealth);
            }
            domination.SetServerHolding(sync.HoldingAll, sync.HoldingAllTime);
        }

        void ApplyRadar(in RadarSync sync)
        {
            if (!InPlay || _session.GameMode.RadarStations is not { } rules)
                return;
            if (_radar == null)
                UseRadar(RadarWorld.Create(rules));
            if (_radar == null || sync.Stations == null)
                return;
            ModeSyncs++;
            if (sync.Captures != null)
                foreach (var c in sync.Captures)
                {
                    if (c.Field >= _radar.Board.FieldCount)
                        continue;
                    var pilots = new List<object>();
                    if (c.Pilots != null)
                        foreach (ulong id in c.Pilots)
                            if (PlaneOf(id) is { } plane)
                                pilots.Add(plane);
                    _radar.ApplyServerCapture(new FieldCapture(c.Field, c.Team, c.OldOwner, pilots));
                }
            for (int i = 0; i < sync.Stations.Length && i < _radar.Board.FieldCount; i++)
            {
                var r = sync.Stations[i];
                _radar.SetServerStation(i, r.Owner, r.Capturing, r.Progress / 255f, r.Contested);
            }
        }

        /// <summary>
        /// Out of lives (Ram Royale), this pilot watches the nearest plane still flying, and the next one when that one
        /// goes down; back in its own plane once it respawns (the next warmup).
        /// </summary>
        void UpdateSpectating()
        {
            var own = _session.LocalPlane;
            var rig = _session.CameraRig;
            bool spectate = own != null && own.Plane != null && !own.Plane.IsAlive && View.IsOut(own.NetworkObjectId);
            if (!spectate)
            {
                if (_spectated != null)
                {
                    _spectated = null;
                    if (rig != null)
                        rig.Spectate(null);
                }
                return;
            }
            if (_spectated != null && _spectated.IsAlive)
                return;
            PlaneController nearest = null;
            float best = float.PositiveInfinity;
            foreach (var plane in PlaneController.All)
            {
                float d = (plane.Position - own.Plane.Position).sqrMagnitude;
                if (plane != own.Plane && plane.IsAlive && d < best)
                    (nearest, best) = (plane, d);
            }
            if (nearest == _spectated)
                return;
            _spectated = nearest;
            if (rig != null)
                rig.Spectate(nearest);
            if (nearest != null)
                Debug.Log($"[Net] out: watching {NetworkPlane.Of(nearest)?.PilotName ?? nearest.name}");
        }

        // ---- Both ----

        string DescribeBanner(in BannerEvent e)
        {
            string banner = $"{NetMatchView.TeamName(e.BannerTeam)}'s banner";
            string pilot = NetworkPlane.Of(e.Pilot as PlaneController)?.PilotName ?? "nobody";
            return e.Kind switch
            {
                BannerEventKind.Grabbed => $"{banner} taken by {pilot}",
                BannerEventKind.Dropped => $"{banner} dropped by {pilot}",
                BannerEventKind.ReturnedByDefender => $"{banner} returned by {pilot}",
                BannerEventKind.ReturnedByTimeout => $"{banner} went home by itself",
                _ => $"{banner} captured by {pilot}",
            };
        }

        /// <summary>
        /// The mode's world for the logs and the panel, alike on every peer: each banner and the captures, e.g. "banners West
        /// home, East taken by Player 1; captures 1 - 0", or each field, e.g. "fields Central West, tower 100%, AA 100/100 |
        /// South West neutral, East capturing 40%", then the radar stations, e.g. "radar Summit Radar East"; in Ram Royale
        /// the rams.
        /// </summary>
        public string ModeText()
        {
            var text = new StringBuilder();
            if (_banners != null)
            {
                var board = _banners.Board;
                text.Append("banners");
                for (int t = 0; t < board.TeamCount; t++)
                {
                    var b = board.Get(t);
                    text.Append(t == 0 ? " " : ", ").Append(NetMatchView.TeamName(t)).Append(' ').Append(b.State switch
                    {
                        BannerState.Carried => $"taken by {NetworkPlane.Of(b.Carrier as PlaneController)?.PilotName ?? "?"}",
                        BannerState.Dropped => $"dropped ({b.ReturnLeft:F0} s)",
                        _ => "home",
                    });
                }
                text.Append("; captures");
                for (int t = 0; t < board.TeamCount; t++)
                    text.Append(t == 0 ? " " : " - ").Append(board.Captures(t));
            }
            if (_fields != null)
            {
                text.Append("fields");
                for (int i = 0; i < _fields.Board.FieldCount; i++)
                {
                    var f = _fields.Board.Get(i);
                    var defenses = _fields.Defenses(i);
                    text.Append(i == 0 ? " " : " / ").Append(_fields.Fields[i].DisplayName).Append(' ')
                        .Append(f.Owner >= 0 ? NetMatchView.TeamName(f.Owner) : "neutral");
                    if (f.CapturingTeam >= 0)
                        text.Append($", {NetMatchView.TeamName(f.CapturingTeam)} capturing {f.Progress * 100f:F0}%");
                    if (f.Contested)
                        text.Append(", contested");
                    if (defenses.Tower != null)
                        text.Append($", tower {defenses.Tower.NormalizedHealth * 100f:F0}%");
                    text.Append(", AA");
                    for (int g = 0; g < defenses.AAGuns.Count; g++)
                        text.Append(g == 0 ? " " : "/").Append(defenses.AAGuns[g] != null && defenses.AAGuns[g].TryGetComponent<GroundTarget>(out var body)
                            ? $"{body.NormalizedHealth * 100f:F0}" : "-");
                }
                var mode = _fields.Mode;
                if (mode.HoldAllToWin > 0f && mode.HoldingAll >= 0)
                    text.Append($"; {NetMatchView.TeamName(mode.HoldingAll)} holds all {mode.HoldingAllTime:F0} s");
                if (_serving)
                {
                    // The server's bots on field duty (live ones): capturers (and how many are flying a capture landing), cover, bombers.
                    int capturing = 0, landing = 0, cover = 0, bombing = 0;
                    foreach (var plane in PlaneController.All)
                        if (plane.IsAlive && plane.TryGetComponent<BotBrain>(out var bot))
                            switch (bot.DominationDuty)
                            {
                                case DominationDuty.Capture:
                                    capturing++;
                                    if (bot.IsCapturing)
                                        landing++;
                                    break;
                                case DominationDuty.Cover: cover++; break;
                                case DominationDuty.BombTower: bombing++; break;
                            }
                    text.Append($"; bots {capturing} capture ({landing} landing), {cover} cover, {bombing} bomb");
                }
            }
            if (_radar != null)
            {
                text.Append(text.Length > 0 ? "; radar" : "radar");
                for (int i = 0; i < _radar.Board.FieldCount; i++)
                {
                    var f = _radar.Board.Get(i);
                    text.Append(i == 0 ? " " : " / ").Append(_radar.Stations[i].DisplayName).Append(' ')
                        .Append(f.Owner >= 0 ? NetMatchView.TeamName(f.Owner) : "neutral");
                    if (f.CapturingTeam >= 0)
                        text.Append($", {NetMatchView.TeamName(f.CapturingTeam)} capturing {f.Progress * 100f:F0}%");
                    if (f.Contested)
                        text.Append(", contested");
                }
                if (_serving)
                {
                    int flying = 0;
                    foreach (var plane in PlaneController.All)
                        if (plane.IsAlive && plane.TryGetComponent<BotBrain>(out var bot) && bot.OnRadarDuty)
                            flying++;
                    text.Append($"; bots {flying} on radar");
                }
            }
            if (_session != null && _session.GameMode.IsFreeForAll)
                text.Append($"rams {Rams}, flying {View.Flying} of {View.Pilots.Count}{(_spectated != null ? $", watching {NetworkPlane.Of(_spectated)?.PilotName}" : "")}");
            if (_supplies != null)
                text.Append(text.Length > 0 ? "; " : "").Append(SupplyText());
            return text.ToString();
        }
    }
}
