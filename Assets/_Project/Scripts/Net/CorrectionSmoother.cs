using UnityEngine;

namespace WingingIt.Net
{
    /// <summary>
    /// Hides the jump when a server snapshot corrects the owner's prediction. The simulation (and the rigidbody) moves
    /// to the corrected pose at once; what's drawn keeps an offset back to where it was and fades it out evenly over
    /// <see cref="Duration"/>, so the model and the camera glide over instead of popping. Drawn pose =
    /// <see cref="Rotation"/> × simulated rotation, simulated position + <see cref="Position"/>.
    /// </summary>
    public class CorrectionSmoother
    {
        /// <summary>
        /// Seconds a correction takes to fade out. Even, not exponential: each frame shows the same small share of it
        /// (at 25 fps and 0.3 s, a 4 m correction is 0.5 m a frame) instead of most of it in the first frame.
        /// </summary>
        public float Duration = 0.3f;
        /// <summary>A correction this big (m) or more is a jump, not an error to hide: it snaps.</summary>
        public float SnapDistance = 25f;

        Vector3 _fromPosition;
        Quaternion _fromRotation = Quaternion.identity;
        float _left;

        public Vector3 Position { get; private set; }
        public Quaternion Rotation { get; private set; } = Quaternion.identity;
        public bool Active => _left > 0f;

        /// <summary>
        /// The simulation just jumped from <paramref name="fromPosition"/> / <paramref name="fromRotation"/> to
        /// <paramref name="toPosition"/> / <paramref name="toRotation"/>: what's drawn stays where it was, and starts
        /// fading again from there.
        /// </summary>
        public void Correct(Vector3 fromPosition, Quaternion fromRotation, Vector3 toPosition, Quaternion toRotation)
        {
            Vector3 position = Position + fromPosition - toPosition;
            if (position.sqrMagnitude >= SnapDistance * SnapDistance || Duration <= 0f)
            {
                Clear();
                return;
            }
            // Drawn before: Rotation × from. Drawn after must match it: newRotation × to.
            Set(position, (Rotation * fromRotation * Quaternion.Inverse(toRotation)).normalized, 1f);
            _fromPosition = Position;
            _fromRotation = Rotation;
            _left = Duration;
        }

        /// <summary>Fades the offset over <paramref name="dt"/> more seconds; at the end it's gone.</summary>
        public void Decay(float dt)
        {
            if (!Active)
                return;
            _left = Mathf.Max(0f, _left - dt);
            Set(_fromPosition, _fromRotation, _left / Duration);
        }

        public void Clear()
        {
            _left = 0f;
            Set(Vector3.zero, Quaternion.identity, 0f);
        }

        void Set(Vector3 position, Quaternion rotation, float share)
        {
            Position = position * share;
            Rotation = Quaternion.Slerp(Quaternion.identity, rotation, share);
        }
    }
}
