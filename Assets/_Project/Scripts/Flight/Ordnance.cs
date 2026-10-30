using System;
using UnityEngine;
using WingingIt.Effects;

namespace WingingIt.Flight
{
    /// <summary>A plane's weapons, as the network names them.</summary>
    public enum WeaponKind : byte
    {
        Guns,
        Rockets,
        Missiles,
        Bombs,
    }

    public enum OrdnanceEventKind : byte
    {
        /// <summary>Fired or dropped one.</summary>
        Launch,
        /// <summary>It went off.</summary>
        Blast,
        /// <summary>A missile lost its target for good (a dodge): it flies on unguided.</summary>
        Lost,
    }

    /// <summary>What a blast went off on, for its effect (<see cref="Explosions.PlayBlast(Vector3, BlastSurface, GroundSurface, float)"/>).</summary>
    public enum BlastSurface : byte
    {
        /// <summary>In the air, or on a plane.</summary>
        Air,
        Water,
        Ground,
    }

    /// <summary>
    /// Something one of a plane's rockets, missiles or bombs did on the network server that every client has to see:
    /// a launch, a blast, or a missile losing its target. A weapon numbers its launches from 1 (<see cref="IOrdnance.Launches"/>);
    /// the blast or loss of that one carries the same number.
    /// </summary>
    public struct OrdnanceEvent
    {
        public OrdnanceEventKind Kind;
        public int Number;
        /// <summary>A launch's origin, or where a blast went off.</summary>
        public Vector3 Point;
        /// <summary>A launch's velocity.</summary>
        public Vector3 Velocity;
        /// <summary>
        /// A missile launch's target; for a blast, the plane it hit, or else the nearest it caught in the blast, so a
        /// client can put the blast beside that plane as it draws it (null: none).
        /// </summary>
        public PlaneController Plane;
        public BlastSurface Surface;
        public GroundSurface Ground;

        public static OrdnanceEvent Launch(int number, Vector3 origin, Vector3 velocity, PlaneController target = null) =>
            new() { Kind = OrdnanceEventKind.Launch, Number = number, Point = origin, Velocity = velocity, Plane = target };

        public static OrdnanceEvent Lost(int number) => new() { Kind = OrdnanceEventKind.Lost, Number = number };
    }

    /// <summary>
    /// A plane's rockets, missiles or bombs, as the network sees them. On the server they're the real thing, and every
    /// launch and blast goes out (<see cref="Broadcast"/>). On a client they damage nothing:
    /// <list type="bullet">
    /// <item>Someone else's plane fires nothing itself; it shows the server's launches and blasts
    /// (<see cref="ShowServerEvent"/>), and its projectiles fly here without hitting anything until the server's blast.</item>
    /// <item>Our own plane fires rockets and bombs at once from its own input (<see cref="PredictsLaunches"/>) and blasts
    /// them where they hit here; the server's launches and blasts of them are ignored. Missiles need the server's lock, so
    /// they come from the server's launch; ours still burst here on contact or passing close to the target as drawn.</item>
    /// </list>
    /// </summary>
    public interface IOrdnance
    {
        WeaponKind Kind { get; }
        int Ammo { get; }
        /// <summary>Launches so far, which numbers each (the first is 1). Never resets, so a number is never reused.</summary>
        int Launches { get; }
        /// <summary>The owner's client fires these from its own input instead of waiting for the server's launch.</summary>
        bool PredictsLaunches { get; }

        /// <summary>Raised on the server (<see cref="SimRole.Authority"/>) for every launch, blast and loss.</summary>
        event Action<OrdnanceEvent> Broadcast;

        /// <summary>
        /// Network client: shows one of the server's events, which happened <paramref name="age"/> s ago on the
        /// timeline it's drawn on (a launch flies on that far).
        /// </summary>
        void ShowServerEvent(in OrdnanceEvent e, float age);

        /// <summary>Network client: the ammo the server says (our own predicted ammo, corrected).</summary>
        void SetServerAmmo(int ammo);

        /// <summary>Network client: the server says one of ours damaged <paramref name="target"/> (hit markers).</summary>
        void ReportServerHit(PlaneHealth target, PartDamageInfo info);
    }
}
