using System;
using System.Collections.Generic;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Match;

namespace WingingIt.Net
{
    /// <summary>
    /// The phases of a match on a network server, round and round: waiting for a pilot (<see cref="MatchPhase.Menu"/>) →
    /// warmup (<see cref="MatchPhase.Countdown"/>: everyone flies, nothing scores) → play (<see cref="MatchPhase.Playing"/>:
    /// the mode's clock runs and kills score) → the scoreboard (<see cref="MatchPhase.Ended"/>, a few seconds, still
    /// flying) → warmup again. With no human pilot left it goes back to waiting from any phase. Pure, so the rules are
    /// EditMode-testable.
    /// </summary>
    public sealed class NetMatchClock
    {
        public NetMatchClock(float warmup, float matchLength, float endHold)
        {
            Warmup = warmup;
            MatchLength = matchLength;
            EndHold = endHold;
        }

        public MatchPhase Phase { get; private set; } = MatchPhase.Menu;
        /// <summary>Seconds left in the warmup, the match or the scoreboard; 0 while waiting.</summary>
        public float TimeLeft { get; private set; }
        public float Warmup { get; set; }
        public float MatchLength { get; set; }
        public float EndHold { get; set; }

        /// <summary>
        /// Runs the phase's timer down by <paramref name="dt"/>; <paramref name="anyPilots"/> is whether a human is in.
        /// True if the phase changed (at most one change per call).
        /// </summary>
        public bool Tick(float dt, bool anyPilots)
        {
            if (!anyPilots)
                return Move(MatchPhase.Menu, 0f);
            if (Phase == MatchPhase.Menu)
                return Move(MatchPhase.Countdown, Warmup);
            TimeLeft = Math.Max(0f, TimeLeft - dt);
            if (TimeLeft > 0f)
                return false;
            return Phase switch
            {
                MatchPhase.Countdown => Move(MatchPhase.Playing, MatchLength),
                MatchPhase.Playing => Move(MatchPhase.Ended, EndHold),
                _ => Move(MatchPhase.Countdown, Warmup),
            };
        }

        /// <summary>Ends a match in play now (a mode's early winner). False from any other phase.</summary>
        public bool End() => Phase == MatchPhase.Playing && Move(MatchPhase.Ended, EndHold);

        bool Move(MatchPhase to, float time)
        {
            if (Phase == to)
                return false;
            Phase = to;
            TimeLeft = time;
            return true;
        }
    }

    /// <summary>Which team a pilot joining a network match flies for.</summary>
    public static class NetTeams
    {
        /// <summary>The team with the fewest human pilots (<paramref name="humans"/>, per team); the lower one on a tie.</summary>
        public static int ForNewPilot(IReadOnlyList<int> humans)
        {
            int best = 0;
            for (int t = 1; t < humans.Count; t++)
                if (humans[t] < humans[best])
                    best = t;
            return best;
        }
    }

    /// <summary>
    /// What a network client knows of the match: the server's last <see cref="MatchState"/>, its clock run on here between
    /// states, and the last few kills (<see cref="KillNotice"/>) as lines for the kill feed. The server keeps one too, from
    /// the same states, so every screen and log reads the match the same way. Pure, so EditMode-testable.
    /// </summary>
    public sealed class NetMatchView
    {
        public const int FeedLength = 5;

        static readonly string[] s_teamNames = { "West", "East" };

        readonly List<PilotLine> _pilots = new();
        readonly List<string> _feed = new();
        int[] _scores = Array.Empty<int>();

        /// <summary>A state has come in.</summary>
        public bool HasState { get; private set; }
        public MatchPhase Phase { get; private set; } = MatchPhase.Menu;
        public float TimeLeft { get; private set; }
        /// <summary>The winning team once the match is over (<see cref="MatchScore.Draw"/> on a tie), else the leader.</summary>
        public int Winner { get; private set; } = MatchScore.Draw;
        /// <summary>The mode's headline: both sides' score, captures or fields held, or planes still flying.</summary>
        public string Result { get; private set; } = "";
        /// <summary>Every pilot is a team of its own: sides are named by their pilot (<see cref="SideName"/>).</summary>
        public bool FreeForAll { get; private set; }
        /// <summary>Every pilot's line, in the mode's scoreboard order (the server's).</summary>
        public IReadOnlyList<PilotLine> Pilots => _pilots;
        /// <summary>The last <see cref="FeedLength"/> kills, oldest first.</summary>
        public IReadOnlyList<string> Feed => _feed;
        /// <summary>Every kill seen this round (since the warmup), for the test logs.</summary>
        public int Kills { get; private set; }
        public int TeamCount => _scores.Length;

        public int TeamScore(int team) => team >= 0 && team < _scores.Length ? _scores[team] : 0;

        public static string TeamName(int team) => team >= 0 && team < s_teamNames.Length ? s_teamNames[team] : $"Team {team + 1}";

        /// <summary>A side's name: West / East, or in a free-for-all the pilot flying for it.</summary>
        public string SideName(int team)
        {
            if (!FreeForAll)
                return TeamName(team);
            foreach (var p in _pilots)
                if (p.Team == team)
                    return p.Name.ToString();
            return $"Pilot {team + 1}";
        }

        /// <summary>The pilot is out of lives (Ram Royale): down for the rest of the match.</summary>
        public bool IsOut(ulong pilot)
        {
            foreach (var p in _pilots)
                if (p.Id == pilot)
                    return p.Out;
            return false;
        }

        /// <summary>Pilots still in it (not out of lives).</summary>
        public int Flying
        {
            get
            {
                int flying = 0;
                foreach (var p in _pilots)
                    if (!p.Out)
                        flying++;
                return flying;
            }
        }

        public void Apply(in MatchState state)
        {
            if (HasState && state.Phase == MatchPhase.Countdown && Phase != MatchPhase.Countdown)
            {
                _feed.Clear(); // a new round
                Kills = 0;
            }
            HasState = true;
            Phase = state.Phase;
            TimeLeft = state.TimeLeft;
            Winner = state.Winner;
            Result = state.Result.ToString();
            FreeForAll = state.FreeForAll;
            _scores = state.TeamScores != null ? (int[])state.TeamScores.Clone() : Array.Empty<int>();
            _pilots.Clear();
            if (state.Pilots != null)
                _pilots.AddRange(state.Pilots);
        }

        /// <summary>Runs the clock on between states.</summary>
        public void Tick(float dt)
        {
            if (Phase != MatchPhase.Menu)
                TimeLeft = Math.Max(0f, TimeLeft - dt);
        }

        public string NameOf(ulong pilot)
        {
            foreach (var p in _pilots)
                if (p.Id == pilot)
                    return p.Name.ToString();
            return $"Pilot {pilot}";
        }

        /// <summary>Adds a kill to the feed and returns its line.</summary>
        public string AddKill(in KillNotice kill)
        {
            string line = KillLine(kill);
            _feed.Add(line);
            if (_feed.Count > FeedLength)
                _feed.RemoveAt(0);
            Kills++;
            return line;
        }

        /// <summary>
        /// "Bot 0-2 (Fighter) shot down Player 1 (+ Bot 0-3 (Support))", "East AA shot down ...", "... rammed down ..."
        /// (Ram Royale), "... forced Player 1 down" (it crashed with someone's damage on it), or "Player 1 crashed".
        /// </summary>
        public string KillLine(in KillNotice kill)
        {
            string victim = NameOf(kill.Victim);
            string killer = kill.Killer != 0 ? NameOf(kill.Killer) : kill.ByAA ? $"{TeamName(kill.KillerTeam)} AA" : null;
            string line = killer == null ? $"{victim} crashed"
                : kill.Cause == DeathCause.Rammed ? $"{killer} rammed down {victim}"
                : kill.Cause is DeathCause.Collision or DeathCause.OutOfBounds && !kill.ByAA ? $"{killer} forced {victim} down"
                : $"{killer} shot down {victim}";
            if (kill.Assisters is { Length: > 0 })
            {
                var helpers = new string[kill.Assisters.Length];
                for (int i = 0; i < helpers.Length; i++)
                    helpers[i] = NameOf(kill.Assisters[i]);
                line += $" (+ {string.Join(", ", helpers)})";
            }
            return line;
        }

        /// <summary>The pilots in the mode's scoreboard order, as the server sent them (Teams: points, then kills, then fewest deaths).</summary>
        public List<PilotLine> Scoreboard() => new(_pilots);

        /// <summary>
        /// One line for the logs and the panel, e.g. "Playing 212 s, West 150 - East 100, 16 pilots, 7 kills", or in a
        /// free-for-all "Playing 95 s, 7 of 16 flying, 9 kills".
        /// </summary>
        public string Summary()
        {
            string text = $"{Phase} {Mathf.CeilToInt(TimeLeft)} s";
            if (FreeForAll)
                return text + $", {Flying} of {_pilots.Count} flying, {Kills} kills";
            for (int t = 0; t < _scores.Length; t++)
                text += $"{(t == 0 ? ", " : " - ")}{TeamName(t)} {_scores[t]}";
            return text + $", {_pilots.Count} pilots, {Kills} kills";
        }
    }
}
