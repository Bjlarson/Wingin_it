using Unity.Netcode;
using UnityEngine;
using WingingIt.Flight;

namespace WingingIt.Net
{
    /// <summary>
    /// One <see cref="FlightInput"/> as it goes over the wire: each axis in a signed byte, the buttons in a bit field,
    /// 6 bytes in all. The owning client flies its own plane on the unpacked copy too (<see cref="Unpack"/>), so its
    /// prediction runs on exactly the input the server will get.
    /// </summary>
    public struct PackedInput : INetworkSerializable
    {
        public sbyte Pitch, Roll, Yaw, Throttle;
        public byte Buttons;
        public byte Style;

        const byte AutoThrottleBit = 1 << 0, BoostBit = 1 << 1, GunsBit = 1 << 2, RocketsBit = 1 << 3,
            MissileBit = 1 << 4, BombBit = 1 << 5, AbilityBit = 1 << 6, EjectBit = 1 << 7;

        public static PackedInput Pack(in FlightInput input)
        {
            byte b = 0;
            if (input.AutoThrottle) b |= AutoThrottleBit;
            if (input.Boost) b |= BoostBit;
            if (input.FireGuns) b |= GunsBit;
            if (input.FireRockets) b |= RocketsBit;
            if (input.FireMissile) b |= MissileBit;
            if (input.DropBomb) b |= BombBit;
            if (input.UseAbility) b |= AbilityBit;
            if (input.Eject) b |= EjectBit;
            return new PackedInput
            {
                Pitch = Axis(input.Pitch),
                Roll = Axis(input.Roll),
                Yaw = Axis(input.Yaw),
                Throttle = Axis(input.Throttle),
                Buttons = b,
                Style = (byte)input.Style,
            };
        }

        public FlightInput Unpack() => new()
        {
            Pitch = Pitch / 127f,
            Roll = Roll / 127f,
            Yaw = Yaw / 127f,
            Throttle = Throttle / 127f,
            AutoThrottle = (Buttons & AutoThrottleBit) != 0,
            Boost = (Buttons & BoostBit) != 0,
            FireGuns = (Buttons & GunsBit) != 0,
            FireRockets = (Buttons & RocketsBit) != 0,
            FireMissile = (Buttons & MissileBit) != 0,
            DropBomb = (Buttons & BombBit) != 0,
            UseAbility = (Buttons & AbilityBit) != 0,
            Eject = (Buttons & EjectBit) != 0,
            Style = (ControlStyle)Style,
        };

        static sbyte Axis(float v) => (sbyte)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 127f);

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Pitch);
            s.SerializeValue(ref Roll);
            s.SerializeValue(ref Yaw);
            s.SerializeValue(ref Throttle);
            s.SerializeValue(ref Buttons);
            s.SerializeValue(ref Style);
        }
    }

    /// <summary>
    /// What the owning client sends every step: its newest inputs, numbered, newest last. Each packet repeats the few
    /// before it, so one lost packet costs nothing (the server skips numbers it already has).
    /// </summary>
    public struct InputPacket : INetworkSerializable
    {
        /// <summary>How many recent inputs each packet carries.</summary>
        public const int Redundancy = 4;

        /// <summary>The number of the last input in <see cref="Inputs"/>; the one before it is one less, and so on.</summary>
        public uint LastSeq;
        /// <summary>
        /// The server time the client was drawing other planes at when it made input <see cref="LastSeq"/>, for lag
        /// compensation (<see cref="LagCompensation"/>); 0 while it has none to draw.
        /// </summary>
        public double ViewTime;
        public PackedInput[] Inputs;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref LastSeq);
            s.SerializeValue(ref ViewTime);
            byte count = (byte)(Inputs?.Length ?? 0);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Inputs = new PackedInput[count];
            for (int i = 0; i < count; i++)
                s.SerializeValue(ref Inputs[i]);
        }
    }
}
