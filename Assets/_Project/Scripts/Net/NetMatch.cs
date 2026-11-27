using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Bots;
using WingingIt.Flight;
using WingingIt.Match;
using WingingIt.Profile;
using WingingIt.World;

namespace WingingIt.Net
{
    /// <summary>
    /// A match of the session's game mode (<see cref="NetSession.GameMode"/>) on a network server, run there and only
    /// shown on the clients.
    /// <list type="bullet">
    /// <item><b>Flow</b> (<see cref="NetMatchClock"/>): waiting until a player is in, then round and round: warmup (everyone
    /// flies, nothing scores), play (the mode's clock; at its start every plane is put back at its spawn, fresh),
    /// the scoreboard for a few seconds, warmup again. With no player left the server waits again and its bots leave.</item>
    /// <item><b>Teams:</b> two, or in a free-for-all one per pilot. A player joins the side with fewest players.</item>
    /// <item><b>Bots</b> are the server's own network planes (<see cref="NetSession.SpawnBot"/>), flown there by a
    /// <see cref="BotBrain"/>: each team is filled to <see cref="TeamSize"/> with the class it's most short of
    /// (<see cref="TeamFill"/>; a free-for-all fills <see cref="TeamSize"/> pilots, one a team); when a player takes a
    /// place, a bot leaves once it's down (or at once outside play).</item>
    /// <item><b>Scoring</b> is the mode's (<see cref="MatchMode"/>, <see cref="MatchScore"/>) from the server's deaths
    /// and rams, whose credit only the server has (only it deals damage), plus the mode's own world in play (banners,
    /// capture fields; see NetMatch.Modes.cs). Each kill in play goes to the clients as a <see cref="KillNotice"/>, each
    /// ram as a <see cref="RamNotice"/>, and the whole match as a <see cref="MatchState"/> on every change and once a
    /// second; all reliable named messages.</item>
    /// <item><b>Lives</b> (Ram Royale): a plane out of lives in play stays down (<see cref="CanRespawn"/>) until the next
    /// warmup puts it back; its pilot watches the others (<see cref="Spectating"/>).</item>
    /// </list>
    /// Every peer reads the match from a <see cref="NetMatchView"/> fed by those same states, the server included.
    /// Pilots are scored as their <see cref="PlaneController"/>, as offline.
    /// </summary>
    public partial class NetMatch : MonoBehaviour
    {
        const string StateMessage = "WingingIt.Match";
        const string KillMessage = "WingingIt.Kill";
        const string RamMessage = "WingingIt.Ram";
        const string PayoutMessage = "WingingIt.Payout";

        [Tooltip("Seconds of warmup before each match: everyone flies, nothing scores.")]
        [SerializeField, Min(0f)] float warmup = 15f;
        [Tooltip("Seconds of play; 0: the mode card's length.")]
        [SerializeField, Min(0f)] float matchLength;
        [Tooltip("Seconds the scoreboard stays up before the next warmup.")]
        [SerializeField, Min(0f)] float endHold = 10f;
        [Tooltip("Planes per team, players and bots together: bots fill the empty places. In a free-for-all, pilots in all (-1: the mode's own).")]
        [SerializeField, Min(-1)] int teamSize = 8;
        [SerializeField] BotDifficulty botDifficulty = BotDifficulty.Normal;
        [Tooltip("The bots' class mix, one weight per class: 3/2/2/1 makes 3 Fighters, 2 Interceptors, 2 Heavies and 1 Support in 8.")]
        [SerializeField] int[] classWeights = { 3, 2, 2, 1 };
        [Tooltip("Seconds between match states while nothing changes.")]
        [SerializeField, Min(0.1f)] float stateInterval = 1f;
        [Tooltip("Seconds between checks for places to fill with bots, or bots to take out.")]
        [SerializeField, Min(0.1f)] float botInterval = 2f;

        NetSession _session;
        NetworkManager _net;
        MatchMode _mode;
        MatchScore _score;
        NetMatchClock _clock;
        bool _serving;
        float _nextState, _nextBots;
        bool _dirty;
        int _teams = 2;
        readonly Dictionary<object, (ulong id, bool bot)> _ids = new();
        readonly List<NetworkPlane> _bots = new();
        int[] _botsMade = new int[2];
        int[] _humans = new int[2];
        readonly List<ulong> _clients = new();

        /// <summary>The match as this peer knows it (the server's own states, on the server).</summary>
        public NetMatchView View { get; } = new();
        public BotDifficulty BotDifficulty => botDifficulty;
        /// <summary>Planes per team, players and bots together (a free-for-all: pilots in all).</summary>
        public int TeamSize => teamSize;
        /// <summary>Server: the bots flying now.</summary>
        public int BotCount => _bots.Count;
        /// <summary>Rams seen this round (the server's, shown on every peer), for the test logs.</summary>
        public int Rams { get; private set; }
        /// <summary>The coins this round paid this peer's pilot once it ended (see <see cref="CoinRates"/>); null before then.</summary>
        public CoinPayout? Payout { get; private set; }
        /// <summary>The XP (and any level-up) this round gave this peer's pilot once it ended (see <see cref="LevelRates"/>); null before then.</summary>
        public XpAward? Xp { get; private set; }
        /// <summary>The skin this round unlocked for this peer's pilot (the first-flight reward); null for none.</summary>
        public SkinCatalog.Skin UnlockedSkin { get; private set; }
        /// <summary>
        /// The watch-an-ad double for the last round this peer's pilot was paid for (see <see cref="DoubleCoinsOffer"/>);
        /// null before the first. It outlives the scoreboard: open through the next warmup, expired once that round's play
        /// starts (an ad still playing then may finish and pay).
        /// </summary>
        public DoubleCoinsOffer CoinDouble { get; private set; }
        /// <summary>When (<see cref="Time.realtimeSinceStartup"/>) <see cref="CoinDouble"/> was offered.</summary>
        public float CoinDoubleAt { get; private set; }

        bool _serverPlayed; // server: this round reached play, so its end pays
        bool _sawPlay; // this round's play was seen here, so its end pays (joining at the scoreboard doesn't)

        void Awake()
        {
            _session = GetComponent<NetSession>();
            _net = GetComponent<NetworkManager>();
        }

        void OnDestroy()
        {
            PlaneHealth.AnyKilled -= OnAnyKilled;
            PlaneController.AnyRammed -= OnAnyRammed;
            EndModeWorld();
        }

        // ---- Server ----

        public void BeginServer()
        {
            _mode = _session.GameMode;
            _teams = _session.TeamCount;
            _botsMade = new int[_teams];
            _humans = new int[_teams];
            var launch = NetLaunch.Current;
            if (launch.TeamSize >= 0)
                teamSize = launch.TeamSize;
            else if (_mode.IsFreeForAll)
                teamSize = _mode.FreeForAllSize;
            if (launch.Warmup >= 0f)
                warmup = launch.Warmup;
            if (launch.MatchLength > 0f)
                matchLength = launch.MatchLength;
            if (_mode is RamRoyaleMode ram)
                ram.BodyHealth = BodyHealthOf;
            float length = matchLength > 0f ? matchLength : _mode.Info != null ? _mode.Info.Length : 300f;
            _clock = new NetMatchClock(warmup, length, endHold);
            _score = _mode.CreateScore(_teams);
            PlaneHealth.AnyKilled += OnAnyKilled;
            PlaneController.AnyRammed += OnAnyRammed;
            _serving = true;
            string mode = _mode.Info != null ? _mode.Info.Name : _mode.GetType().Name;
            string size = _mode.IsFreeForAll ? $"free for all, {teamSize} pilots" : $"{teamSize} a side";
            Debug.Log($"[Net] match: {mode}, {size}, warmup {warmup:0} s, {length:0} s of play, scoreboard {endHold:0} s");
        }

        /// <summary>Server: the team a player joining now flies for (the one with fewest players).</summary>
        public int TeamForNewPilot()
        {
            CountHumans();
            return NetTeams.ForNewPilot(_humans);
        }

        /// <summary>
        /// Server: whether <paramref name="plane"/> comes back after going down. Always outside play; in play, while the
        /// mode gives it lives (Ram Royale's one).
        /// </summary>
        public bool CanRespawn(PlaneController plane) =>
            !_serving || _clock.Phase != MatchPhase.Playing || _mode.CanRespawn(_score.Get(plane));

        void Update()
        {
            View.Tick(Time.deltaTime);
            if (!_serving)
            {
                TickModeClient(Time.deltaTime);
                UpdateSpectating();
                return;
            }
            if (!_net.IsListening)
                return;
            CountHumans();
            int humans = 0;
            foreach (int h in _humans)
                humans += h;
            if (_clock.Tick(Time.deltaTime, humans > 0))
                OnPhase();
            if (_clock.Phase is MatchPhase.Countdown or MatchPhase.Playing)
                RegisterPilots();
            if (_clock.Phase == MatchPhase.Playing)
            {
                TickModeWorld(Time.deltaTime);
                _mode.Tick(_score, Time.deltaTime);
                if (_mode.EarlyWinner(_score) != null && _clock.End())
                    OnPhase();
            }
            if (Time.time >= _nextBots)
            {
                _nextBots = Time.time + botInterval;
                RefreshBots();
            }
            if (_dirty || Time.time >= _nextState)
                SendState();
            SendModeState();
            UpdateSpectating();
        }

        void OnPhase()
        {
            switch (_clock.Phase)
            {
                case MatchPhase.Countdown:
                    EndModeWorld(); // the fields and banners as built while nobody's scoring
                    NewScore();
                    foreach (var plane in new List<NetworkPlane>(NetworkPlane.All))
                        plane.ServerRespawnIfDown(); // out of lives last round: back in for the warmup
                    break;
                case MatchPhase.Playing:
                    _serverPlayed = true;
                    NewScore(); // the warmup's kills don't count
                    _session.LineUpForTakeoff(new List<NetworkPlane>(NetworkPlane.All)); // everyone fresh: the opening takeoff
                    StartModeWorld();
                    break;
                case MatchPhase.Ended:
                    Debug.Log($"[Net] match result: {_mode.ResultLine(_score, SideName)}");
                    SettlePayouts();
                    break;
                case MatchPhase.Menu:
                    EndModeWorld();
                    RemoveBots(); // nobody to play with
                    break;
            }
            _dirty = true;
        }

        void NewScore()
        {
            _score = _mode.CreateScore(_teams);
            Rams = 0;
            RegisterPilots();
        }

        void CountHumans()
        {
            System.Array.Clear(_humans, 0, _humans.Length);
            foreach (var plane in NetworkPlane.All)
                if (!plane.IsBot && plane.Team >= 0 && plane.Team < _humans.Length)
                    _humans[plane.Team]++;
        }

        void RegisterPilots()
        {
            int before = _score.Pilots.Count;
            foreach (var plane in NetworkPlane.All)
                if (plane.Plane != null)
                    Ref(plane);
            if (_score.Pilots.Count != before)
                _dirty = true;
        }

        /// <summary>The pilot of <paramref name="plane"/> for the score (registered, so it has a line).</summary>
        PilotRef Ref(NetworkPlane plane)
        {
            _ids[plane.Plane] = (plane.NetworkObjectId, plane.IsBot);
            _score.Register(plane.Plane, plane.PilotName, plane.Team);
            return new PilotRef(plane.Plane, plane.PilotName, plane.Team);
        }

        (ulong id, bool bot) Identify(object pilot) => _ids.TryGetValue(pilot, out var id) ? id : (0UL, false);

        /// <summary>A side's name in the headline: West / East, or in a free-for-all the pilot flying for it.</summary>
        string SideName(int team)
        {
            if (!_mode.IsFreeForAll)
                return NetMatchView.TeamName(team);
            foreach (var p in _score.Pilots)
                if (p.Team == team)
                    return p.Name;
            return $"Pilot {team + 1}";
        }

        /// <summary>A pilot's body HP for Ram Royale's time-out tiebreak (0 if it's down).</summary>
        static float BodyHealthOf(object pilot)
        {
            if (pilot is not PlaneController plane || plane == null || !plane.IsAlive || !plane.TryGetComponent(out PlaneHealth health))
                return 0f;
            var body = health.GetPart(PlanePartType.Body);
            return body != null ? body.Health : 0f;
        }

        void OnAnyKilled(KillInfo kill)
        {
            if (!_serving || kill.Victim == null)
                return;
            ServerCarrierDown(kill.Victim.Plane); // a towed banner falls however its carrier went down
            if (_clock.Phase != MatchPhase.Playing)
                return;
            var victim = NetworkPlane.Of(kill.Victim.Plane);
            if (victim == null)
                return;
            var killer = NetworkPlane.Of(kill.Killer);
            int? killerTeam = kill.Killer != null ? kill.Killer.Team : kill.Source is AAGun aa ? aa.Team : null;
            var helpers = new List<PilotRef>();
            var helperIds = new List<ulong>();
            foreach (var helper in kill.Assisters)
            {
                var net = NetworkPlane.Of(helper);
                if (net == null)
                    continue;
                helpers.Add(Ref(net));
                if (net.Team != victim.Team)
                    helperIds.Add(net.NetworkObjectId);
            }
            _mode.RecordKill(_score, new KillRecord(Ref(victim), killer != null ? Ref(killer) : default, killerTeam, helpers));
            SendState(); // first, so the feed knows every name
            var notice = new KillNotice
            {
                Victim = victim.NetworkObjectId,
                Killer = killer != null ? killer.NetworkObjectId : 0,
                KillerTeam = killerTeam ?? -1,
                ByAA = killer == null && kill.Source is AAGun,
                Cause = kill.Cause,
                Assisters = helperIds.ToArray(),
            };
            ShowKill(notice);
            Send(KillMessage, notice);
        }

        /// <summary>Two planes rammed here (ram damage on: only ever on the server): scored in play, shown everywhere.</summary>
        void OnAnyRammed(RamInfo ram)
        {
            var hitter = NetworkPlane.Of(ram.Hitter);
            var victim = NetworkPlane.Of(ram.Victim);
            if (!_serving || hitter == null || victim == null)
                return;
            if (_clock.Phase == MatchPhase.Playing)
            {
                _mode.RecordRam(_score, Ref(hitter), Ref(victim), ram.HitterDamage, ram.VictimDamage);
                _dirty = true;
            }
            var notice = new RamNotice
            {
                Hitter = hitter.NetworkObjectId,
                Victim = victim.NetworkObjectId,
                HitterTook = ram.HitterDamage,
                VictimTook = ram.VictimDamage,
                ClosingSpeed = ram.ClosingSpeed,
            };
            ShowRam(notice);
            Send(RamMessage, notice);
        }

        void RefreshBots()
        {
            _bots.RemoveAll(b => b == null);
            if (_clock.Phase == MatchPhase.Menu)
            {
                RemoveBots();
                return;
            }
            CountHumans();
            for (int team = 0; team < _teams; team++)
            {
                int want = BotsWanted(team);
                int have = 0;
                foreach (var bot in _bots)
                    if (bot.Team == team)
                        have++;
                for (; have < want; have++)
                    if (!SpawnBot(team))
                        break;
                // A bot gives its place up once it's down; outside play, at once.
                for (int i = _bots.Count - 1; i >= 0 && have > want; i--)
                {
                    var bot = _bots[i];
                    if (bot.Team != team || (_clock.Phase == MatchPhase.Playing && bot.Plane != null && bot.Plane.IsAlive))
                        continue;
                    bot.NetworkObject.Despawn();
                    _bots.RemoveAt(i);
                    have--;
                    _dirty = true;
                }
            }
        }

        /// <summary>Bots <paramref name="team"/> wants: the team's places its players leave; a free-for-all's first <see cref="TeamSize"/> teams one pilot each.</summary>
        int BotsWanted(int team) => _mode.IsFreeForAll
            ? team < teamSize ? Mathf.Max(0, 1 - _humans[team]) : 0
            : TeamFill.BotsWanted(teamSize, _humans[team]);

        bool SpawnBot(int team)
        {
            var classes = _session.Classes;
            var counts = new int[classes.Count];
            foreach (var plane in NetworkPlane.All)
                if ((_mode.IsFreeForAll || plane.Team == team) && plane.ClassIndex < counts.Length)
                    counts[plane.ClassIndex]++; // a free-for-all mixes classes across the whole field
            int cls = TeamFill.PickClass(counts, classWeights);
            if (cls < 0 || cls >= classes.Count || classes[cls] == null)
                return false;
            int slot = _botsMade[team]++;
            string name = _mode.IsFreeForAll ? $"Bot {team} ({classes[cls].displayName})" : $"Bot {team}-{slot + 1} ({classes[cls].displayName})";
            _bots.Add(_session.SpawnBot(team, cls, slot, name));
            _dirty = true;
            return true;
        }

        void RemoveBots()
        {
            foreach (var bot in _bots)
                if (bot != null && bot.IsSpawned)
                    bot.NetworkObject.Despawn();
            _bots.Clear();
        }

        void SendState()
        {
            _dirty = false;
            _nextState = Time.time + stateInterval;
            var state = MatchState.From(_clock.Phase, _clock.TimeLeft, _score, _mode, Identify, SideName);
            Apply(state);
            Send(StateMessage, state);
        }

        /// <summary>
        /// The round is over: the server works out each human pilot's coins and XP from its own scoreboard and rates and
        /// sends each pilot theirs (the host applies its own). Bots and a round nobody saw played pay nothing.
        /// </summary>
        void SettlePayouts()
        {
            if (!_serverPlayed)
                return;
            _serverPlayed = false;
            int winner = _mode.Winner(_score);
            foreach (var plane in NetworkPlane.All)
            {
                if (plane.IsBot || plane.Plane == null)
                    continue;
                PilotScore line = null;
                foreach (var p in _score.Pilots)
                    if (p.Pilot == (object)plane.Plane)
                    {
                        line = p;
                        break;
                    }
                if (line == null)
                    continue; // never registered
                var notice = PayoutNotice.Settle(line.Points, winner != MatchScore.Draw && winner == line.Team);
                Debug.Log($"[Net] payout: {line.Name} {notice.Coins} +{notice.XpBase + notice.XpScore + notice.XpWin} xp");
                if (plane.IsOwner)
                    ApplyPayout(notice);
                else
                {
                    using var writer = new FastBufferWriter(64, Allocator.Temp);
                    writer.WriteNetworkSerializable(notice);
                    _net.CustomMessagingManager.SendNamedMessage(PayoutMessage, plane.OwnerClientId, writer, NetworkDelivery.ReliableSequenced);
                }
            }
        }

        void Send<T>(string message, in T value) where T : INetworkSerializable
        {
            _clients.Clear();
            foreach (ulong id in _net.ConnectedClientsIds)
                if (id != _net.LocalClientId) // a host reads its own view
                    _clients.Add(id);
            if (_clients.Count == 0)
                return;
            using var writer = new FastBufferWriter(256, Allocator.Temp, 64 * 1024);
            writer.WriteNetworkSerializable(value);
            _net.CustomMessagingManager.SendNamedMessage(message, _clients, writer, NetworkDelivery.ReliableFragmentedSequenced);
        }

        // ---- Client ----

        public void BeginClient()
        {
            var messages = _net.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(StateMessage, (_, reader) =>
            {
                reader.ReadNetworkSerializable(out MatchState state);
                Apply(state);
            });
            messages.RegisterNamedMessageHandler(KillMessage, (_, reader) =>
            {
                reader.ReadNetworkSerializable(out KillNotice kill);
                ShowKill(kill);
            });
            messages.RegisterNamedMessageHandler(RamMessage, (_, reader) =>
            {
                reader.ReadNetworkSerializable(out RamNotice ram);
                ShowRam(ram);
            });
            messages.RegisterNamedMessageHandler(PayoutMessage, (_, reader) =>
            {
                reader.ReadNetworkSerializable(out PayoutNotice payout);
                ApplyPayout(payout);
            });
            BeginModeClient();
        }

        // ---- Both ----

        /// <summary>Takes a state into the view, logging each new phase (and the scoreboard at the end) alike on every peer.</summary>
        void Apply(in MatchState state)
        {
            bool changed = !View.HasState || View.Phase != state.Phase;
            View.Apply(state);
            if (!changed)
                return;
            if (!_serving && View.Phase is MatchPhase.Countdown or MatchPhase.Menu)
                EndModeWorld(); // a new round: the client's copy of the banners and fields goes back as built too
            if (View.Phase == MatchPhase.Countdown)
                Rams = 0;
            if (View.Phase != MatchPhase.Ended)
            {
                Payout = null;
                Xp = null;
                UnlockedSkin = null;
            }
            if (View.Phase == MatchPhase.Playing)
            {
                _sawPlay = true;
                if (CoinDouble is { Current: DoubleCoinsOffer.State.Open })
                    Debug.Log($"[Net] double coins offer over: +{CoinDouble.Bonus} not taken");
                CoinDouble?.Expire(); // the warmup was the last chance
            }
            Debug.Log($"[Net] match: {View.Summary()}");
            if (View.Phase == MatchPhase.Ended)
            {
                Debug.Log($"[Net] scoreboard: {ScoreboardText(" | ")}");
            }
        }

        /// <summary>
        /// The server's settlement for this peer's own pilot arrived: into the local save (the cloud save carries it from
        /// there). Only for a round whose play was seen here, and once.
        /// </summary>
        void ApplyPayout(in PayoutNotice notice)
        {
            if (!_sawPlay)
                return;
            _sawPlay = false;
            CoinRates.Grant(PlayerProfile.Current, notice.Coins);
            Payout = notice.Coins;
            Xp = LevelRates.Current.Grant(PlayerProfile.Current, notice.XpBase, notice.XpScore, notice.XpWin);
            UnlockedSkin = SkinCatalog.Current.GrantFirstFlight(PlayerProfile.Current);
            CoinDouble?.Expire();
            CoinDouble = new DoubleCoinsOffer(notice.Coins);
            CoinDoubleAt = Time.realtimeSinceStartup;
            Debug.Log($"[Net] paid by the server: {Payout} {Xp}");
        }

        void ShowKill(in KillNotice kill) => Debug.Log($"[Net] kill: {View.AddKill(kill)}");

        void ShowRam(in RamNotice ram)
        {
            Rams++;
            Debug.Log($"[Net] ram: {View.NameOf(ram.Hitter)} rammed {View.NameOf(ram.Victim)} at {ram.ClosingSpeed:F0} m/s "
                + $"({ram.VictimTook:F0} dealt, {ram.HitterTook:F0} taken)");
        }

        /// <summary>
        /// The result and every pilot's line in the mode's order, e.g. "West 350 - East 200, West wins · WEST 2 – 0 EAST ·
        /// CAPTURES | Bot 0-1 (Fighter) (West) 2/1/0 120 cap 1".
        /// </summary>
        public string ScoreboardText(string separator)
        {
            var text = new StringBuilder();
            if (!View.FreeForAll)
                for (int t = 0; t < View.TeamCount; t++)
                    text.Append(t == 0 ? "" : " - ").Append(NetMatchView.TeamName(t)).Append(' ').Append(View.TeamScore(t));
            text.Append(View.FreeForAll ? "" : ", ").Append(View.Winner == MatchScore.Draw ? "a draw"
                : $"{View.SideName(View.Winner)} {(View.Phase == MatchPhase.Ended ? "wins" : "leads")}");
            if (!string.IsNullOrEmpty(View.Result) && _session.GameMode is not TeamsMode) // Teams' headline is just the scores
                text.Append(" · ").Append(View.Result);
            foreach (var p in View.Scoreboard())
            {
                text.Append(separator).Append(View.FreeForAll ? $"{p.Name}" : $"{p.Name} ({NetMatchView.TeamName(p.Team)})")
                    .Append($" {p.Kills}/{p.Assists}/{p.Deaths} {p.Points}");
                if (p.Captures > 0)
                    text.Append($" cap {p.Captures}");
                if (p.Rams > 0)
                    text.Append($" rams {p.Rams}");
                if (p.Place > 0)
                    text.Append($" #{p.Place}");
                else if (p.Out)
                    text.Append(" out");
            }
            return text.ToString();
        }
    }
}
