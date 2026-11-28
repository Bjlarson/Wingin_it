using UnityEngine;
using UnityEngine.Rendering;
using WingingIt.Effects;
using WingingIt.Profile;
using WingingIt.World;

namespace WingingIt.Flight
{
    /// <summary>
    /// Air made visible round a plane (Phase 11 VFX pass): thin white vapour streaming off both wingtips in a hard pull
    /// or a barrel roll, and a <see cref="VfxKind.CloudPunch"/> of torn-off wisps where it punches into or out of a
    /// cloud. It reads the plane's own state, so remote planes show it too. The tips ride the plane itself, and a
    /// side whose wing is gone stops. Driven by <see cref="PlaneVisuals"/>.
    /// </summary>
    public sealed class PlaneVapour
    {
        /// <summary>Pull (g) where vapour starts and where it's at its thickest.</summary>
        public const float StartG = 6f, FullG = 12f;
        /// <summary>Seconds a stretch of vapour lasts: ~50 m behind a plane at 80 m/s.</summary>
        public const float Lifetime = 0.6f;
        /// <summary>Width (m) of each tip's ribbon at the tip and at its tail, for a class of visual scale 1.</summary>
        public const float StartWidth = 0.18f, EndWidth = 0.7f;
        /// <summary>Most opaque a ribbon gets (at full strength, at the tip).</summary>
        public const float MaxAlpha = 0.85f;
        /// <summary>Slowest a plane punches a cloud (m/s): slower and it just drifts in.</summary>
        public const float PunchSpeed = 25f;
        /// <summary>How often (s) it checks whether the plane is in cloud.</summary>
        public const float CloudCheckInterval = 0.1f;

        readonly Transform _root;
        readonly TrailRenderer[] _tips = new TrailRenderer[2];
        readonly Vector3[] _tipLocal = new Vector3[2];
        readonly float[] _tinted = { -1f, -1f };
        float _scale = 1f;
        float _strength;
        bool _inCloud, _cloudKnown;
        float _nextCloudCheck;

        /// <param name="root">The plane's transform: the ribbons ride it, not a wing that can break off.</param>
        public PlaneVapour(Transform root) => _root = root;

        /// <summary>How thick the vapour is now, 0..1 (for tests).</summary>
        public float Strength => _strength;

        /// <summary>Whether the tip on <paramref name="side"/> (0 left, 1 right) is streaming vapour now (for tests).</summary>
        public bool IsEmitting(int side) => _tips[side] != null && _tips[side].emitting;

        /// <summary>The g a plane pulls at <paramref name="speed"/> m/s turning its nose at <paramref name="pitchRate"/> °/s (either way).</summary>
        public static float PullG(float pitchRate, float speed) =>
            1f + Mathf.Abs(pitchRate) * Mathf.Deg2Rad * Mathf.Max(0f, speed) / 9.81f;

        /// <summary>
        /// How thick the vapour is, 0..1: none below <see cref="StartG"/>, then thicker up to <see cref="FullG"/>; a
        /// barrel roll streams it at full strength. Only in the air.
        /// </summary>
        public static float StrengthAt(float g, bool barrelRolling, bool airborne)
        {
            if (!airborne)
                return 0f;
            return barrelRolling ? 1f : Mathf.Clamp01(Mathf.InverseLerp(StartG, FullG, g));
        }

        /// <summary>Whether crossing a cloud's edge at <paramref name="speed"/> m/s throws off a <see cref="VfxKind.CloudPunch"/>.</summary>
        public static bool Punches(bool wasInside, bool inside, float speed, bool airborne) =>
            wasInside != inside && airborne && speed >= PunchSpeed;

        /// <summary>Where the wingtips are (plane space) and the class's visual scale.</summary>
        public void Place(Vector3 leftTip, Vector3 rightTip, float scale)
        {
            _tipLocal[0] = leftTip;
            _tipLocal[1] = rightTip;
            _scale = Mathf.Max(0.1f, scale);
            for (int i = 0; i < 2; i++)
                if (_tips[i] != null)
                {
                    _tips[i].transform.localPosition = _tipLocal[i];
                    _tips[i].widthCurve = Width();
                }
        }

        /// <summary>
        /// Per frame. <paramref name="g"/> is the plane's pull, <paramref name="leftWing"/> / <paramref name="rightWing"/>
        /// whether each wing is still on.
        /// </summary>
        public void Update(bool airborne, float g, bool barrelRolling, bool leftWing, bool rightWing, float speed, Vector3 velocity)
        {
            _strength = StrengthAt(g, barrelRolling, airborne);
            UpdateTip(0, _strength > 0f && leftWing);
            UpdateTip(1, _strength > 0f && rightWing);
            UpdateCloud(airborne, speed, velocity);
        }

        /// <summary>The plane is down: the ribbons stop and their last stretch fades out where it was.</summary>
        public void Detach()
        {
            for (int i = 0; i < 2; i++)
            {
                var tip = _tips[i];
                if (tip == null)
                    continue;
                tip.emitting = false;
                tip.transform.SetParent(null, true);
                Object.Destroy(tip.gameObject, Lifetime);
                _tips[i] = null;
                _tinted[i] = -1f;
            }
            _cloudKnown = false;
        }

        /// <summary>Back in the air after a respawn: no ribbon joined across the jump, no punch for where it appears.</summary>
        public void Clear()
        {
            foreach (var tip in _tips)
                if (tip != null)
                {
                    tip.emitting = false;
                    tip.Clear();
                }
            _cloudKnown = false;
        }

        void UpdateTip(int side, bool emit)
        {
            var tip = _tips[side];
            if (emit && tip == null)
                tip = _tips[side] = CreateTip(side);
            if (tip == null)
                return;
            if (emit && Mathf.Abs(_strength - _tinted[side]) > 0.05f) // re-tint only on a real change (a Gradient allocates)
            {
                _tinted[side] = _strength;
                tip.colorGradient = Colors(_strength);
            }
            if (tip.emitting != emit)
                tip.emitting = emit;
        }

        TrailRenderer CreateTip(int side)
        {
            var material = TrailCatalog.Current.Material;
            if (material == null)
                return null; // no trail material in this build: no vapour either
            var go = new GameObject(side == 0 ? "VapourLeft" : "VapourRight");
            go.transform.SetParent(_root, false);
            go.transform.localPosition = _tipLocal[side];
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = Lifetime;
            trail.minVertexDistance = 1f;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.autodestruct = false;
            trail.numCapVertices = 1;
            trail.sharedMaterial = material;
            trail.widthCurve = Width();
            trail.emitting = false;
            return trail;
        }

        AnimationCurve Width() =>
            new(new Keyframe(0f, StartWidth * _scale), new Keyframe(1f, EndWidth * _scale));

        /// <summary>White, fading out down the ribbon; fainter the lighter the pull.</summary>
        public static Gradient Colors(float strength)
        {
            float a = MaxAlpha * Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(strength));
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.9f, 0.94f, 1f), 1f) },
                new[] { new GradientAlphaKey(a, 0f), new GradientAlphaKey(a * 0.6f, 0.3f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        void UpdateCloud(bool airborne, float speed, Vector3 velocity)
        {
            if (Time.time < _nextCloudCheck)
                return;
            _nextCloudCheck = Time.time + CloudCheckInterval;
            if (CloudBank.All.Count == 0)
                return;
            bool inside = CloudCover.IsInside(_root.position);
            if (_cloudKnown && Punches(_inCloud, inside, speed, airborne))
            {
                var facing = velocity.sqrMagnitude > 1f ? Quaternion.LookRotation(velocity) : _root.rotation;
                Vfx.Play(VfxKind.CloudPunch, _root.position, facing, _scale);
            }
            _inCloud = inside;
            _cloudKnown = true;
        }
    }
}
