using UnityEngine;

namespace WingingIt.Flight
{
    /// <summary>Who decides what happens to a plane (see <see cref="PlaneController.Role"/>).</summary>
    public enum SimRole
    {
        /// <summary>Simulated here, and what happens here is final: offline play, the server, a host's planes.</summary>
        Authority,
        /// <summary>
        /// A network client's own plane: simulated here from its own input so it answers at once, but the server's
        /// snapshots correct it, and deaths, damage, rams and lost parts are the server's to decide (it flies through a
        /// fast hit until the server says what happened).
        /// </summary>
        Predicted,
        /// <summary>Someone else's plane on a network client: not simulated, posed from the server's snapshots.</summary>
        Interpolated,
    }

    /// <summary>
    /// Everything the flight simulation carries from one step to the next, so a step can be saved, sent and replayed:
    /// the server sends it in each snapshot, a client restores it and replays its unacknowledged inputs on top. Derived
    /// readouts (out of bounds, auto-braking, sputtering) aren't here: the next step works them out again. The landing
    /// gear and the ability carry theirs in it too.
    /// </summary>
    public struct PlaneState
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Velocity;
        public Vector3 Path;
        public Vector3 AngularRates;
        public float Speed;
        public float Throttle;
        public float SinkSpeed;
        public float StallLift;
        public float DamageLift;
        public float LiftFactor;
        public float EffectiveThrust;
        public float BoostMeter;
        public float BoostCooldown;
        public float BoundaryOverride;
        public float OutOfBoundsTime;
        public float WobbleSeed;
        public float SimTime;
        public float ForcedRollRate;
        public float ForcedRollTime;
        public float GroundPitch;
        public float GearExtension;
        public bool GearWantsDown;
        /// <summary>The ability's effect is running (<see cref="PlaneAbility.CaptureState"/>).</summary>
        public bool AbilityActive;
        /// <summary>Seconds left of the ability's effect while it runs, else of its cooldown.</summary>
        public float AbilityTimeLeft;
        /// <summary>The ability button is still held from the press that last counted.</summary>
        public bool AbilityLatched;
        public bool IsBoosting;
        public bool IsGrounded;
        public bool Reversing;
        public bool TakeoffRun;
        public bool HasTouchedDown;

        /// <summary>How far apart two states are, for deciding whether a prediction needs correcting.</summary>
        public static bool Matches(in PlaneState a, in PlaneState b, float positionTolerance, float angleTolerance, float speedTolerance) =>
            (a.Position - b.Position).sqrMagnitude <= positionTolerance * positionTolerance
            && Quaternion.Angle(a.Rotation, b.Rotation) <= angleTolerance
            && Mathf.Abs(a.Speed - b.Speed) <= speedTolerance
            && a.IsGrounded == b.IsGrounded
            && a.GearWantsDown == b.GearWantsDown
            && a.AbilityActive == b.AbilityActive;
    }

    public partial class PlaneController
    {
        SimRole _role;
        bool _replaying;
        /// <summary>Inside <see cref="Replay"/>: re-flying steps already flown, so what they announce was announced then.</summary>
        public bool IsReplaying => _replaying;
        bool _networkDeath;
        Vector3 _renderOffset;
        Quaternion _renderRotationOffset = Quaternion.identity;

        /// <summary>
        /// Where the plane is drawn: its transform plus the fading offset that hides a prediction correction
        /// (<see cref="SetRenderOffset"/>). What the model and the camera follow; physics and hits use the transform.
        /// </summary>
        public Vector3 RenderPosition => transform.position + _renderOffset;
        public Quaternion RenderRotation => _renderRotationOffset * transform.rotation;
        /// <summary>The world-space offset the model is drawn at, rotation first: see <see cref="RenderPosition"/>.</summary>
        public Vector3 RenderOffset => _renderOffset;
        public Quaternion RenderRotationOffset => _renderRotationOffset;

        /// <summary>
        /// Where the hitboxes are right now: the rigidbody's pose. Within a step that's where the last step left the plane,
        /// since the rigidbody only moves to <see cref="Position"/> in the physics update after it.
        /// </summary>
        public Pose HitboxPose => new(_rb.position, _rb.rotation);

        /// <summary>Draws the plane <paramref name="position"/> away and turned by <paramref name="rotation"/> (world space).</summary>
        public void SetRenderOffset(Vector3 position, Quaternion rotation)
        {
            _renderOffset = position;
            _renderRotationOffset = rotation;
        }

        /// <summary>
        /// Authority (the default) simulates and decides everything here. On a network client the server's planes are
        /// <see cref="SimRole.Predicted"/> (our own) or <see cref="SimRole.Interpolated"/> (everyone else's).
        /// </summary>
        public SimRole Role
        {
            get => _role;
            set
            {
                _role = value;
                if (_rb != null)
                    _rb.interpolation = value == SimRole.Interpolated ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
            }
        }

        /// <summary>The simulation's state after the latest step.</summary>
        public PlaneState CaptureState()
        {
            var s = new PlaneState
            {
                Position = _position,
                Rotation = _rotation,
                Velocity = _velocity,
                Path = _path,
                AngularRates = _angularRates,
                Speed = Speed,
                Throttle = Throttle,
                SinkSpeed = _sinkSpeed,
                StallLift = _stallLift,
                DamageLift = _damageLift,
                LiftFactor = LiftFactor,
                EffectiveThrust = EffectiveThrust,
                BoostMeter = BoostMeter,
                BoostCooldown = _boostCooldown,
                BoundaryOverride = _boundaryOverride,
                OutOfBoundsTime = OutOfBoundsTime,
                WobbleSeed = _wobbleSeed,
                SimTime = _simTime,
                ForcedRollRate = _forcedRollRate,
                ForcedRollTime = _forcedRollTime,
                GroundPitch = _groundPitch,
                IsBoosting = IsBoosting,
                IsGrounded = IsGrounded,
                Reversing = _reversing,
                TakeoffRun = _takeoffRun,
                HasTouchedDown = HasTouchedDown,
            };
            if (_gear != null)
                _gear.CaptureState(out s.GearExtension, out s.GearWantsDown);
            if (_ability != null)
                _ability.CaptureState(out s.AbilityActive, out s.AbilityTimeLeft, out s.AbilityLatched);
            return s;
        }

        /// <summary>
        /// Puts the simulation back to <paramref name="s"/> (a server snapshot), pose included. With
        /// <paramref name="teleport"/> the transform jumps there too; without, the next step moves it there smoothly.
        /// </summary>
        public void RestoreState(in PlaneState s, bool teleport = false)
        {
            // First: starting or ending an effect touches the flight (a barrel roll's), which the rest then puts back.
            if (_ability != null)
                _ability.RestoreState(s.AbilityActive, s.AbilityTimeLeft, s.AbilityLatched);
            _position = s.Position;
            _rotation = s.Rotation;
            _velocity = s.Velocity;
            _path = s.Path;
            _angularRates = s.AngularRates;
            Speed = s.Speed;
            Throttle = s.Throttle;
            _sinkSpeed = s.SinkSpeed;
            _stallLift = s.StallLift;
            _damageLift = s.DamageLift;
            LiftFactor = s.LiftFactor;
            EffectiveThrust = s.EffectiveThrust;
            BoostMeter = s.BoostMeter;
            _boostCooldown = s.BoostCooldown;
            _boundaryOverride = s.BoundaryOverride;
            OutOfBoundsTime = s.OutOfBoundsTime;
            _wobbleSeed = s.WobbleSeed;
            _simTime = s.SimTime;
            _forcedRollRate = s.ForcedRollRate;
            _forcedRollTime = s.ForcedRollTime;
            _groundPitch = s.GroundPitch;
            IsBoosting = s.IsBoosting;
            IsGrounded = s.IsGrounded;
            _reversing = s.Reversing;
            _takeoffRun = s.TakeoffRun;
            HasTouchedDown = s.HasTouchedDown;
            if (_gear != null)
                _gear.RestoreState(s.GearExtension, s.GearWantsDown);
            if (teleport)
                SnapPose();
        }

        /// <summary>
        /// Runs one more step with <paramref name="input"/> right now, outside FixedUpdate: how a client replays the
        /// inputs the server hasn't acknowledged yet on top of a restored snapshot. Touchdown events stay quiet (they
        /// already fired the first time), and the landing gear and the ability step too.
        /// </summary>
        public void Replay(FlightInput input, float dt)
        {
            _replaying = true;
            _input = input;
            // The sweeps start from the rigidbody, which only catches up with the simulation in the physics step.
            _rb.position = _position;
            _rb.rotation = _rotation;
            Step(dt);
            if (_gear != null && IsAlive)
                _gear.ReplayStep(dt);
            if (_ability != null)
                _ability.ReplayStep(dt);
            _replaying = false;
        }

        /// <summary>Moves the rigidbody and transform to the simulated pose at once (no interpolation from where it was).</summary>
        public void SnapPose()
        {
            _rb.position = _position;
            _rb.rotation = _rotation;
            transform.SetPositionAndRotation(_position, _rotation);
        }

        /// <summary>
        /// Poses an <see cref="SimRole.Interpolated"/> plane between two snapshots: the pose blends, everything else
        /// (speed, throttle, gear, boost: what the visuals and HUD read) comes from the newer one.
        /// </summary>
        public void ShowInterpolated(in PlaneState newer, Vector3 position, Quaternion rotation)
        {
            RestoreState(newer);
            _position = position;
            _rotation = rotation;
            SnapPose();
        }

        /// <summary>The server says this plane died: destroys it here the usual way (explosion, wreck, events).</summary>
        public void CrashFromNetwork(Vector3 point, DeathCause cause)
        {
            _networkDeath = true;
            Crash(point, cause);
            _networkDeath = false;
        }
    }
}
