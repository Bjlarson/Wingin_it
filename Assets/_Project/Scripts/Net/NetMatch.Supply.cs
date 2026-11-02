using System.Collections.Generic;
using UnityEngine;
using WingingIt.Bots;
using WingingIt.Flight;
using WingingIt.Match;

namespace WingingIt.Net
{
    /// <summary>
    /// Teams' supply drops online: the server runs the <see cref="SupplyWorld"/> (the schedule, the spots, who takes a
    /// crate, the repair and the points; the repaired plane's HP and ammo reach its owner in the snapshots) and sends a
    /// <see cref="SupplySync"/> once a second and whenever a crate comes or goes. A client keeps its own copy, only moving
    /// the crates down between syncs, so the HUD and the bots read the same as offline.
    /// </summary>
    public partial class NetMatch
    {
        const string SupplyMessage = "WingingIt.Supplies";

        [Tooltip("Seconds between supply syncs while no crate comes or goes.")]
        [SerializeField, Min(0.1f)] float supplyInterval = 1f;

        SupplyWorld _supplies;
        readonly List<SupplyTake> _supplyTakes = new();
        readonly List<(int id, Vector3 ground, float age)> _supplyLines = new();
        float _nextSupplies;

        /// <summary>The supply drops of the match in play (the server's, or this client's copy), or null.</summary>
        public SupplyWorld Supplies => _supplies;

        void UseSupplies(SupplyWorld world)
        {
            _supplies = world;
            _nextSupplies = 0f;
            if (world == null)
                return;
            world.DropAppeared += OnSupplyDropped;
            world.DropTaken += OnSupplyTaken;
        }

        void EndSupplies()
        {
            _supplies?.Dispose();
            _supplies = null;
            _supplyTakes.Clear();
        }

        void OnSupplyDropped(SupplyDrop d)
        {
            Debug.Log($"[Net] supply: crate {d.Id} coming down at ({d.Ground.x:F0}, {d.Ground.y:F0}, {d.Ground.z:F0})");
            if (_serving)
                _nextSupplies = 0f; // send it now
        }

        void OnSupplyTaken(SupplyDrop d, PlaneController plane, int team)
        {
            string pilot = NetworkPlane.Of(plane) is { } net ? net.PilotName : plane != null ? plane.name : "?";
            Debug.Log($"[Net] supply: crate {d.Id} taken by {pilot} ({NetMatchView.TeamName(team)})");
            if (!_serving)
                return;
            _supplyTakes.Add(new SupplyTake { Id = (ushort)d.Id, Team = (sbyte)team, Pilot = IdOf(plane) });
            _nextSupplies = 0f;
            _dirty = true; // the score moved
        }

        void SendSupplies()
        {
            if (_supplies == null || Time.time < _nextSupplies)
                return;
            _nextSupplies = Time.time + supplyInterval;
            var drops = _supplies.Drops;
            var lines = new SupplyLine[drops.Count];
            for (int i = 0; i < lines.Length; i++)
                lines[i] = new SupplyLine
                {
                    Id = (ushort)drops[i].Id,
                    Ground = drops[i].Ground,
                    Age = (ushort)Mathf.Clamp(Mathf.RoundToInt(drops[i].Age * 10f), 0, ushort.MaxValue),
                };
            Send(SupplyMessage, new SupplySync { Drops = lines, Takes = _supplyTakes.ToArray() });
            _supplyTakes.Clear();
        }

        void ApplySupplies(in SupplySync sync)
        {
            if (!InPlay || _session.GameMode.SupplyDrops is not { } rules)
                return;
            if (_supplies == null)
                UseSupplies(SupplyWorld.Create(rules));
            ModeSyncs++;
            if (sync.Takes != null)
                foreach (var t in sync.Takes)
                    _supplies.ApplyServerTake(t.Id, PlaneOf(t.Pilot), t.Team);
            _supplyLines.Clear();
            if (sync.Drops != null)
                foreach (var d in sync.Drops)
                    _supplyLines.Add((d.Id, d.Ground, d.Age / 10f));
            _supplies.ApplyServer(_supplyLines);
        }

        /// <summary>The crates for the logs and the panel, e.g. "supplies 1 out (120 m up), 3 dropped, 2 taken; bots 1 on a run".</summary>
        string SupplyText()
        {
            if (_supplies == null)
                return "";
            var text = new System.Text.StringBuilder($"supplies {_supplies.Drops.Count} out");
            if (_supplies.Drops.Count > 0)
            {
                text.Append(" (");
                for (int i = 0; i < _supplies.Drops.Count; i++)
                {
                    var d = _supplies.Drops[i];
                    text.Append(i == 0 ? "" : ", ").Append(d.Landed ? "landed" : $"{d.Position.y - d.Ground.y:F0} m up");
                }
                text.Append(')');
            }
            text.Append($", {_supplies.Dropped} dropped, {_supplies.Taken} taken");
            if (_serving)
            {
                int running = 0;
                var runs = new System.Text.StringBuilder();
                foreach (var brain in BotBrain.All)
                    if (brain.SupplyRunTarget is { } run)
                    {
                        running++;
                        var plane = brain.GetComponent<PlaneController>();
                        runs.Append($" {Vector3.Distance(plane.Position, run.Position):F0} m{(brain.IsEngaged ? " fighting" : "")},");
                    }
                text.Append($"; bots {running} on a run").Append(runs.Length > 0 ? $" ({runs.ToString(1, runs.Length - 2)})" : "");
            }
            return text.ToString();
        }
    }
}
