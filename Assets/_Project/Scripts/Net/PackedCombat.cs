using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Effects;
using WingingIt.Flight;

namespace WingingIt.Net
{
    /// <summary>
    /// Every part's HP as a snapshot carries it: one byte per <see cref="PlanePartType"/>, its share of the part's max
    /// HP in 255ths, 6 bytes in all. Only a part at 0 HP packs to 0, so a part hanging on by a sliver never shows as lost.
    /// The body's HP gives the <see cref="BodyDamageState"/>, and the zeros the lost-parts mask.
    /// </summary>
    public struct PackedHealth : INetworkSerializable
    {
        /// <summary>Byte <c>i</c> (from the low end) is part <c>i</c>.</summary>
        public ulong Parts;

        public static byte Quantize(float fraction) =>
            fraction <= 0f ? (byte)0 : (byte)Mathf.Clamp(Mathf.CeilToInt(fraction * 255f - 1e-3f), 1, 255);

        public static PackedHealth Pack(IReadOnlyList<float> fractions)
        {
            ulong parts = 0;
            for (int i = 0; i < PlanePart.TypeCount; i++)
                parts |= (ulong)Quantize(fractions[i]) << (8 * i);
            return new PackedHealth { Parts = parts };
        }

        public static PackedHealth From(PlaneHealth health)
        {
            ulong parts = 0;
            for (int i = 0; i < PlanePart.TypeCount; i++)
            {
                var part = health.GetPart((PlanePartType)i);
                parts |= (ulong)Quantize(part != null ? part.NormalizedHealth : 1f) << (8 * i);
            }
            return new PackedHealth { Parts = parts };
        }

        public float Fraction(PlanePartType type) => ((Parts >> (8 * (int)type)) & 0xff) / 255f;

        /// <summary>Fills <paramref name="fractions"/> (one per part type) for <see cref="PlaneHealth.ApplyServerHealth"/>.</summary>
        public void Unpack(float[] fractions)
        {
            for (int i = 0; i < PlanePart.TypeCount; i++)
                fractions[i] = Fraction((PlanePartType)i);
        }

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            uint low = (uint)Parts;
            ushort high = (ushort)(Parts >> 32);
            s.SerializeValue(ref low);
            s.SerializeValue(ref high);
            if (s.IsReader)
                Parts = low | (ulong)high << 32;
        }
    }

    /// <summary>A plane's guns as a snapshot carries them: heat in 255ths and whether they're firing, overheated, jammed.</summary>
    public struct PackedGuns : INetworkSerializable
    {
        const byte FiringBit = 1, OverheatedBit = 2, JammedBit = 4;

        public byte Heat;
        public byte Flags;

        public bool Firing => (Flags & FiringBit) != 0;
        public bool Overheated => (Flags & OverheatedBit) != 0;
        public bool Jammed => (Flags & JammedBit) != 0;
        public float HeatFraction => Heat / 255f;

        public static PackedGuns Pack(float heat, bool firing, bool overheated, bool jammed) => new()
        {
            Heat = (byte)Mathf.RoundToInt(Mathf.Clamp01(heat) * 255f),
            Flags = (byte)((firing ? FiringBit : 0) | (overheated ? OverheatedBit : 0) | (jammed ? JammedBit : 0)),
        };

        public static PackedGuns From(PlaneGuns guns) =>
            guns != null ? Pack(guns.Heat, guns.IsFiring, guns.IsOverheated, guns.IsJammed) : default;

        public void ApplyTo(PlaneGuns guns)
        {
            if (guns != null)
                guns.ApplyServerState(HeatFraction, Overheated, Jammed, Firing);
        }

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Heat);
            s.SerializeValue(ref Flags);
        }
    }

    /// <summary>
    /// A plane's rockets, missiles and bombs as a snapshot carries them: each one's ammo, and the missiles' lock (the
    /// target's network id and progress; 3 bytes with no lock, 11 with one).
    /// </summary>
    public struct PackedOrdnance : INetworkSerializable
    {
        public byte Rockets, Missiles, Bombs;
        /// <summary>0: no lock; else 1 + the lock's progress in 254ths (so a lock just started still names its target).</summary>
        public byte Lock;
        public ulong LockTarget;

        public bool HasLock => Lock > 0;
        public float LockProgress => Lock > 0 ? (Lock - 1) / 254f : 0f;

        public static PackedOrdnance Pack(int rockets, int missiles, int bombs, ulong lockTarget = 0, float lockProgress = 0f, bool locking = false) => new()
        {
            Rockets = Count(rockets),
            Missiles = Count(missiles),
            Bombs = Count(bombs),
            Lock = locking ? (byte)(1 + Mathf.RoundToInt(Mathf.Clamp01(lockProgress) * 254f)) : (byte)0,
            LockTarget = locking ? lockTarget : 0,
        };

        static byte Count(int n) => (byte)Mathf.Clamp(n, 0, 255);

        public int Ammo(WeaponKind kind) => kind switch
        {
            WeaponKind.Rockets => Rockets,
            WeaponKind.Missiles => Missiles,
            WeaponKind.Bombs => Bombs,
            _ => 0,
        };

        public PackedOrdnance WithAmmo(WeaponKind kind, int ammo)
        {
            var copy = this;
            switch (kind)
            {
                case WeaponKind.Rockets: copy.Rockets = Count(ammo); break;
                case WeaponKind.Missiles: copy.Missiles = Count(ammo); break;
                case WeaponKind.Bombs: copy.Bombs = Count(ammo); break;
            }
            return copy;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Rockets);
            s.SerializeValue(ref Missiles);
            s.SerializeValue(ref Bombs);
            s.SerializeValue(ref Lock);
            if (Lock > 0)
                s.SerializeValue(ref LockTarget);
            else if (s.IsReader)
                LockTarget = 0;
        }
    }

    /// <summary>
    /// An <see cref="OrdnanceEvent"/> on the wire: which weapon, what happened to which of its launches, and when (server
    /// time, on the snapshots' clock). A launch carries its origin and velocity, and a missile's target; a blast carries
    /// where it went off and on what, and if it was at a plane, the point in that plane's own space too, so each client
    /// draws it beside the plane as drawn there. A loss carries only the number.
    /// </summary>
    public struct OrdnanceMessage : INetworkSerializable
    {
        public WeaponKind Weapon;
        public OrdnanceEventKind Kind;
        public ushort Number;
        public double ServerTime;
        public Vector3 Point;
        public Vector3 Velocity;
        /// <summary>A launch's target or a blast's plane (network id; 0: none).</summary>
        public ulong Plane;
        public Vector3 LocalPoint;
        public BlastSurface Surface;
        public GroundSurface Ground;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Weapon);
            s.SerializeValue(ref Kind);
            s.SerializeValue(ref Number);
            s.SerializeValue(ref ServerTime);
            if (Kind == OrdnanceEventKind.Lost)
                return;
            s.SerializeValue(ref Point);
            s.SerializeValue(ref Plane);
            if (Kind == OrdnanceEventKind.Launch)
            {
                s.SerializeValue(ref Velocity);
                return;
            }
            s.SerializeValue(ref Surface);
            s.SerializeValue(ref Ground);
            if (Plane != 0)
                s.SerializeValue(ref LocalPoint);
        }
    }

    /// <summary>
    /// One of a plane's weapons damaging another plane, as the server saw it: which weapon, which plane and part, where
    /// on it (in the target's own space, so a bullet's spark lands on the target as each client draws it), and the
    /// damage it did.
    /// </summary>
    public struct WeaponHit : INetworkSerializable
    {
        public WeaponKind Weapon;
        public ulong Target;
        public byte Part;
        public Vector3 LocalPoint;
        public float Damage;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Weapon);
            s.SerializeValue(ref Target);
            s.SerializeValue(ref Part);
            s.SerializeValue(ref LocalPoint);
            s.SerializeValue(ref Damage);
        }
    }
}
