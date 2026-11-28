using UnityEngine;
using WingingIt.Effects;

namespace WingingIt.CameraSystem
{
    /// <summary>
    /// Speed lines (Phase 11 VFX pass): thin white streaks rushing past the edges of the view while the followed plane
    /// boosts or dives past its top speed. One <see cref="VfxKind.SpeedLines"/> emitter rides the camera, simulated in
    /// its space, and swells and fades with the speed. Off with the SPEED LINES setting
    /// (<see cref="Settings.GameSettings"/>). Driven by <see cref="FlightCameraRig"/>.
    /// </summary>
    public sealed class SpeedLines
    {
        /// <summary>How far ahead of the camera (m) the streaks start.</summary>
        public const float Ahead = 20f;
        /// <summary>Fraction of top speed where lines start without boost, and where they're at full strength.</summary>
        public const float StartSpeed = 1f, FullSpeed = 1.4f;
        /// <summary>How fast (per second) the strength follows its target, up and down.</summary>
        public const float Fade = 4f;

        readonly Transform _camera;
        VfxEffect _effect;
        int _streaks = -1;

        public SpeedLines(Transform camera) => _camera = camera;

        /// <summary>How strong the lines are now, 0..1.</summary>
        public float Strength { get; private set; }

        /// <summary>Whether an emitter is out and streaming (for tests).</summary>
        public bool IsEmitting => _effect != null && _effect.IsEmitting && Strength > 0.01f;

        /// <summary>
        /// The lines wanted for a plane at <paramref name="normalizedSpeed"/> of its top speed: full while boosting,
        /// otherwise from <see cref="StartSpeed"/> up to <see cref="FullSpeed"/> (a dive). None on the ground or when off.
        /// </summary>
        public static float TargetStrength(float normalizedSpeed, bool boosting, bool airborne, bool enabled)
        {
            if (!enabled || !airborne)
                return 0f;
            return boosting ? 1f : Mathf.Clamp01(Mathf.InverseLerp(StartSpeed, FullSpeed, normalizedSpeed));
        }

        /// <summary>Per frame, after the camera has moved.</summary>
        public void Update(float target, float dt)
        {
            Strength = Mathf.MoveTowards(Strength, Mathf.Clamp01(target), Fade * dt);
            if (Strength <= 0f && _effect == null)
                return;
            if (_effect == null || !_effect.IsEmitting)
            {
                _effect = Vfx.Attach(VfxKind.SpeedLines, _camera, Vector3.forward * Ahead);
                if (_effect == null)
                    return; // no VFX pack (or not playing)
                _streaks = _effect.IndexOf("Streaks");
            }
            _effect.Tune(_streaks, Strength, 1f);
        }

        /// <summary>The camera is going away: the lines already out finish, and none follow.</summary>
        public void Stop()
        {
            _effect?.Stop();
            _effect = null;
            Strength = 0f;
        }
    }
}
