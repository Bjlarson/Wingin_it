using System.Collections.Generic;
using WingingIt.Flight;
using WingingIt.World;

namespace WingingIt.Match
{
    /// <summary>
    /// Runs the radar stations in the level (<see cref="RadarRules"/>): every <see cref="RadarStation"/> starts neutral,
    /// the planes inside each one's capture zone go to the board each frame, and a station the board flips is handed to
    /// the capturing team (<see cref="RadarStation.SetOwner"/>), which from then on sees the enemies near it. Owned by
    /// <see cref="MatchManager"/> (offline) or <c>NetMatch</c> (online) while a mode with stations is in play;
    /// <see cref="Dispose"/> makes them neutral scenery again. On a network client the server's board is the truth: the
    /// client's world isn't ticked, and takes each station from the server (<see cref="SetServerStation"/>,
    /// <see cref="ApplyServerCapture"/>).
    /// </summary>
    public sealed class RadarWorld
    {
        readonly RadarRules _rules;
        readonly RadarStation[] _stations;
        readonly List<FieldSample> _samples = new();
        readonly List<FieldCapture> _captures = new();

        RadarWorld(RadarRules rules, RadarStation[] stations)
        {
            _rules = rules;
            _stations = stations;
        }

        /// <summary>The radar stations of the match in progress, or null (the bots and HUD read it).</summary>
        public static RadarWorld Active { get; private set; }

        public FieldBoard Board => _rules.Board;
        public RadarRules Rules => _rules;
        /// <summary>The stations, in board order (by name, then west to east).</summary>
        public IReadOnlyList<RadarStation> Stations => _stations;
        /// <summary>Raised for every station that changes hands (the HUD's callouts).</summary>
        public event System.Action<FieldCapture> Captured;

        /// <summary>The level's radar stations under <paramref name="rules"/>, every one neutral; null if it has none.</summary>
        public static RadarWorld Create(RadarRules rules)
        {
            if (RadarStation.All.Count == 0)
                return null;
            var stations = new List<RadarStation>(RadarStation.All);
            stations.Sort((a, b) =>
            {
                int byName = string.CompareOrdinal(a.DisplayName, b.DisplayName);
                return byName != 0 ? byName : a.Position.x.CompareTo(b.Position.x);
            });
            foreach (var s in stations)
                s.SetOwner(RadarStation.Neutral, 0f);
            rules.SetStations(stations.Count);
            return Active = new RadarWorld(rules, stations.ToArray());
        }

        /// <summary>The board index of <paramref name="station"/>, or -1.</summary>
        public int IndexOf(RadarStation station) => System.Array.IndexOf(_stations, station);

        /// <summary>The station whose capture zone <paramref name="plane"/> is in, or -1.</summary>
        public int ZoneOf(PlaneController plane)
        {
            if (plane == null || !plane.IsAlive)
                return -1;
            for (int i = 0; i < _stations.Length; i++)
                if (_stations[i] != null && _rules.InZone(plane.Position, _stations[i].Position))
                    return i;
            return -1;
        }

        /// <summary>One frame of play: planes in the zones into the board, captured stations to their new owners and the score.</summary>
        public void Tick(MatchScore score, float dt)
        {
            _samples.Clear();
            foreach (var plane in PlaneController.All)
            {
                if (!plane.IsAlive || plane.Team < 0)
                    continue;
                int station = ZoneOf(plane);
                if (station >= 0)
                    _samples.Add(new FieldSample(plane, plane.Team, station));
            }

            _captures.Clear();
            Board.Update(dt, _samples, _captures);
            foreach (var c in _captures)
                Hand(c);
            if (_captures.Count > 0 && score != null)
                _rules.Apply(score, _captures);
        }

        void Hand(in FieldCapture c)
        {
            _stations[c.Field].SetOwner(c.Team, _rules.RevealRadius);
            Captured?.Invoke(c);
        }

        /// <summary>Network client: station <paramref name="station"/> as the server's board has it.</summary>
        public void SetServerStation(int station, int owner, int capturing, float progress, bool contested)
        {
            var f = Board.Get(station);
            if (_stations[station].Owner != owner)
                _stations[station].SetOwner(owner, _rules.RevealRadius); // a capture this client missed
            f.Owner = owner;
            f.CapturingTeam = capturing;
            f.Progress = progress;
            f.Contested = contested;
        }

        /// <summary>Network client: a station the server's board flipped, handed over here as it was there (for callouts too).</summary>
        public void ApplyServerCapture(in FieldCapture capture)
        {
            Board.Get(capture.Field).Owner = capture.Team;
            Hand(capture);
        }

        /// <summary>Match over (or the mode changed): every station neutral scenery again.</summary>
        public void Dispose()
        {
            if (Active == this)
                Active = null;
            foreach (var s in _stations)
                if (s != null)
                    s.SetOwner(RadarStation.Neutral, 0f);
        }
    }
}
