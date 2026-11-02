using System.Collections.Generic;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.World;

namespace WingingIt.Match
{
    /// <summary>One supply crate out in the match: where it comes down, how long it's been out, and its picture.</summary>
    public sealed class SupplyDrop
    {
        /// <summary>Counts up through the match, so the network can name it.</summary>
        public int Id;
        /// <summary>Where it lands: the ground (or sea) under its spot.</summary>
        public Vector3 Ground;
        /// <summary>Seconds since it appeared.</summary>
        public float Age;
        public SupplyCrate Crate;
        /// <summary>The crate's foot now, coming down over <see cref="Ground"/>.</summary>
        public Vector3 Position;
        public bool Landed;
    }

    /// <summary>
    /// Runs the supply drops of a match (<see cref="SupplyRules"/>): on its schedule a crate appears over a spot away from
    /// the home fields and comes down; the nearest living plane within reach takes it (a full repair and rearm,
    /// <see cref="PlaneHealth.RestoreAll"/>, and the points), and one nobody takes is gone after a while on the ground.
    /// Owned by <see cref="MatchManager"/> (offline) or <c>NetMatch</c> (online) while a mode with drops is in play;
    /// <see cref="Dispose"/> clears the crates. On a network client the server's drops are the truth: the client's
    /// world only moves the crates down between syncs (<see cref="TickPictures"/>) and takes the server's list
    /// (<see cref="ApplyServer"/>, <see cref="ApplyServerTake"/>).
    /// </summary>
    public sealed class SupplyWorld
    {
        readonly SupplyRules _rules;
        readonly List<SupplyDrop> _drops = new();
        readonly List<Vector3> _planes = new();
        readonly List<PlaneController> _planeRefs = new();
        readonly List<Vector2> _homes = new();
        readonly System.Random _rng;
        float _clock, _lastDrop = -1f;
        Vector2? _lastSpot;
        int _nextId = 1;

        SupplyWorld(SupplyRules rules)
        {
            _rules = rules;
            _rng = new System.Random(rules.Seed != 0 ? rules.Seed : System.Environment.TickCount);
        }

        /// <summary>The supply drops of the match in progress, or null (the bots and HUD read it).</summary>
        public static SupplyWorld Active { get; private set; }

        public SupplyRules Rules => _rules;
        /// <summary>The crates out now, oldest first.</summary>
        public IReadOnlyList<SupplyDrop> Drops => _drops;
        /// <summary>Crates dropped and taken this match, for the logs.</summary>
        public int Dropped { get; private set; }
        public int Taken { get; private set; }
        /// <summary>Seconds of play this world has run.</summary>
        public float Clock => _clock;

        /// <summary>Raised for every crate that appears (the HUD's callout).</summary>
        public event System.Action<SupplyDrop> DropAppeared;
        /// <summary>Raised for every crate taken: the crate, the plane that took it and its team.</summary>
        public event System.Action<SupplyDrop, PlaneController, int> DropTaken;

        /// <summary>A match's supply drops under <paramref name="rules"/>, none out yet.</summary>
        public static SupplyWorld Create(SupplyRules rules)
        {
            Active?.Dispose();
            return Active = new SupplyWorld(rules);
        }

        /// <summary>The crate called <paramref name="id"/>, or null.</summary>
        public SupplyDrop Find(int id)
        {
            foreach (var d in _drops)
                if (d.Id == id)
                    return d;
            return null;
        }

        /// <summary>
        /// One frame of play (offline or the server): a crate in when one's due, every crate down a little, the nearest
        /// plane within reach of each takes it, and the ones on the ground too long go.
        /// </summary>
        public void Tick(MatchScore score, float dt)
        {
            _clock += dt;
            if (_rules.Due(_clock, _lastDrop, _drops.Count))
                DropNow();

            _planes.Clear();
            _planeRefs.Clear();
            foreach (var plane in PlaneController.All)
                if (plane.IsAlive && plane.Team >= 0)
                {
                    _planes.Add(plane.Position);
                    _planeRefs.Add(plane);
                }

            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                var d = _drops[i];
                Age(d, dt);
                int taker = _rules.Taker(d.Position, _planes);
                if (taker >= 0)
                {
                    var plane = _planeRefs[taker];
                    plane.GetComponent<PlaneHealth>()?.RestoreAll(); // parts, HP; the weapons restock on Restored
                    if (score != null)
                        _rules.Apply(score, plane, plane.Team);
                    Take(d, plane, plane.Team);
                }
                else if (d.Age >= _rules.Lifetime)
                    Remove(d);
            }
        }

        /// <summary>Network client: the crates down a little between the server's syncs.</summary>
        public void TickPictures(float dt)
        {
            _clock += dt;
            foreach (var d in _drops)
                Age(d, dt);
        }

        /// <summary>Drops a crate now, at the next spot (offline or the server; tests call it to skip the wait).</summary>
        public SupplyDrop DropNow()
        {
            _lastDrop = _clock;
            Vector2 center = Vector2.zero;
            float radius = 2000f;
            var boundary = FlightBoundary.Active;
            if (boundary != null)
            {
                center = new Vector2(boundary.Center.x, boundary.Center.z);
                radius = boundary.radius;
            }
            _homes.Clear();
            foreach (var field in Airfield.All)
                if (field.IsHome && field.IsOpen)
                    _homes.Add(new Vector2(field.transform.position.x, field.transform.position.z));
            var spot = _rules.PickPoint(_rng, center, radius, _homes, _lastSpot);
            _lastSpot = spot;
            return DropAt(new Vector3(spot.x, GroundHeight(spot, boundary), spot.y));
        }

        /// <summary>Drops a crate that lands on <paramref name="ground"/> (tests aim one at a plane).</summary>
        public SupplyDrop DropAt(Vector3 ground) => Add(_nextId++, ground, 0f);

        SupplyDrop Add(int id, Vector3 ground, float age)
        {
            var d = new SupplyDrop { Id = id, Ground = ground, Age = age };
            d.Position = ground + Vector3.up * _rules.HeightAt(age);
            d.Landed = age >= _rules.FallTime;
            d.Crate = SupplyCrate.Spawn(d.Position);
            d.Crate.Place(d.Position, d.Landed, age);
            _drops.Add(d);
            Dropped++;
            DropAppeared?.Invoke(d);
            return d;
        }

        void Age(SupplyDrop d, float dt)
        {
            d.Age += dt;
            d.Position = d.Ground + Vector3.up * _rules.HeightAt(d.Age);
            d.Landed = d.Age >= _rules.FallTime;
            if (d.Crate != null)
                d.Crate.Place(d.Position, d.Landed, d.Age);
        }

        void Take(SupplyDrop d, PlaneController plane, int team)
        {
            Taken++;
            Remove(d);
            DropTaken?.Invoke(d, plane, team);
        }

        void Remove(SupplyDrop d)
        {
            _drops.Remove(d);
            if (d.Crate != null)
                Object.Destroy(d.Crate.gameObject);
            d.Crate = null;
        }

        /// <summary>The top of whatever's under <paramref name="spot"/> (terrain, a roof, the sea at 0), planes aside.</summary>
        static float GroundHeight(Vector2 spot, FlightBoundary boundary)
        {
            float top = (boundary != null ? boundary.ceiling : 1500f) + 500f;
            var hits = Physics.RaycastAll(new Vector3(spot.x, top, spot.y), Vector3.down, top + 100f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MinValue;
            foreach (var hit in hits)
                if (hit.point.y > best && hit.collider.GetComponentInParent<PlaneController>() == null)
                    best = hit.point.y;
            return best > float.MinValue ? best : 0f;
        }

        /// <summary>
        /// Network client: the crates the server has out (id, landing spot, age). New ones appear (with their callout),
        /// the rest follow the server's age, and any not listed are gone.
        /// </summary>
        public void ApplyServer(IReadOnlyList<(int id, Vector3 ground, float age)> drops)
        {
            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                bool listed = false;
                foreach (var s in drops)
                    listed |= s.id == _drops[i].Id;
                if (!listed)
                    Remove(_drops[i]);
            }
            foreach (var s in drops)
            {
                var d = Find(s.id);
                if (d == null)
                    Add(s.id, s.ground, s.age);
                else
                {
                    d.Age = s.age;
                    Age(d, 0f);
                }
            }
        }

        /// <summary>Network client: crate <paramref name="id"/> was taken by <paramref name="plane"/> (null if not known here) of <paramref name="team"/>.</summary>
        public void ApplyServerTake(int id, PlaneController plane, int team)
        {
            var d = Find(id);
            if (d == null)
                return;
            Take(d, plane, team);
        }

        /// <summary>Match over (or the mode changed): every crate gone.</summary>
        public void Dispose()
        {
            if (Active == this)
                Active = null;
            foreach (var d in _drops)
                if (d.Crate != null)
                    Object.Destroy(d.Crate.gameObject);
            _drops.Clear();
        }
    }
}
