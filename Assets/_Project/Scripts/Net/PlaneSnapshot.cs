using Unity.Netcode;
using WingingIt.Flight;

namespace WingingIt.Net
{
    /// <summary>
    /// What the server sends about one plane, every other physics step (25 a second): its whole <see cref="PlaneState"/>, the last
    /// owner input it flew (<see cref="AckSeq"/>), the server time it was taken, and its life (alive or dead, and which
    /// spawn this is, so a client sees a respawn as a jump and not a flight across the map), every part's HP and the
    /// guns' state, the rockets', missiles' and bombs' ammo and the missile lock, the ability's state, and whether it's
    /// towing a banner (Capture the Banner's drag, which the owner's prediction has to fly with). Full floats for
    /// the flight state for now, about 150 bytes; packing it down is for the bandwidth pass.
    /// </summary>
    public struct PlaneSnapshot : INetworkSerializable
    {
        public double ServerTime;
        public uint AckSeq;
        /// <summary>Goes up by one at every spawn.</summary>
        public ushort Life;
        public bool Alive;
        public DeathCause DeathCause;
        /// <summary>Towing an enemy banner: the carrier's drag is on (<see cref="Flight.BannerDrag"/>).</summary>
        public bool CarryingBanner;
        public PlaneState State;
        public PackedHealth Health;
        public PackedGuns Guns;
        public PackedOrdnance Ordnance;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref ServerTime);
            s.SerializeValue(ref AckSeq);
            s.SerializeValue(ref Life);
            s.SerializeValue(ref Alive);
            s.SerializeValue(ref DeathCause);
            s.SerializeValue(ref CarryingBanner);
            s.SerializeValue(ref Health);
            s.SerializeValue(ref Guns);
            s.SerializeValue(ref Ordnance);
            ref var p = ref State;
            s.SerializeValue(ref p.Position);
            s.SerializeValue(ref p.Rotation);
            s.SerializeValue(ref p.Velocity);
            s.SerializeValue(ref p.Path);
            s.SerializeValue(ref p.AngularRates);
            s.SerializeValue(ref p.Speed);
            s.SerializeValue(ref p.Throttle);
            s.SerializeValue(ref p.SinkSpeed);
            s.SerializeValue(ref p.StallLift);
            s.SerializeValue(ref p.DamageLift);
            s.SerializeValue(ref p.LiftFactor);
            s.SerializeValue(ref p.EffectiveThrust);
            s.SerializeValue(ref p.BoostMeter);
            s.SerializeValue(ref p.BoostCooldown);
            s.SerializeValue(ref p.BoundaryOverride);
            s.SerializeValue(ref p.OutOfBoundsTime);
            s.SerializeValue(ref p.WobbleSeed);
            s.SerializeValue(ref p.SimTime);
            s.SerializeValue(ref p.ForcedRollRate);
            s.SerializeValue(ref p.ForcedRollTime);
            s.SerializeValue(ref p.GroundPitch);
            s.SerializeValue(ref p.GearExtension);
            s.SerializeValue(ref p.AbilityTimeLeft);
            byte flags = 0;
            if (s.IsWriter)
                flags = (byte)((p.GearWantsDown ? 1 : 0) | (p.IsBoosting ? 2 : 0) | (p.IsGrounded ? 4 : 0)
                    | (p.Reversing ? 8 : 0) | (p.TakeoffRun ? 16 : 0) | (p.HasTouchedDown ? 32 : 0)
                    | (p.AbilityActive ? 64 : 0) | (p.AbilityLatched ? 128 : 0));
            s.SerializeValue(ref flags);
            if (s.IsReader)
            {
                p.GearWantsDown = (flags & 1) != 0;
                p.IsBoosting = (flags & 2) != 0;
                p.IsGrounded = (flags & 4) != 0;
                p.Reversing = (flags & 8) != 0;
                p.TakeoffRun = (flags & 16) != 0;
                p.HasTouchedDown = (flags & 32) != 0;
                p.AbilityActive = (flags & 64) != 0;
                p.AbilityLatched = (flags & 128) != 0;
            }
        }
    }
}
