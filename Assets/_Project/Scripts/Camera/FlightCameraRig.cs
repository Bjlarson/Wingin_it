using Unity.Cinemachine;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Settings;

namespace WingingIt.CameraSystem
{
    /// <summary>
    /// Third-person chase pose for the plane. A Cinemachine camera hard-locks to this transform;
    /// this rig decides where it sits and owns the mouse-aim direction.
    /// <para>Mouse-aim: the mouse turns the camera and the plane chases where the camera looks.
    /// Direct: the camera trails the plane with a little lag and partial roll.</para>
    /// Sensitivities are scaled, and the base FOV set, by <see cref="GameSettings"/>; Speed FOV off holds the base FOV.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class FlightCameraRig : MonoBehaviour
    {
        [SerializeField] PlaneController target;
        [SerializeField] CinemachineCamera cinemachineCamera;

        [Header("Framing")]
        [SerializeField] Vector3 offset = new Vector3(0f, 3.5f, -16f);
        [Tooltip("The camera looks at a point this far ahead of the plane.")]
        [SerializeField] float lookAheadDistance = 40f;
        [Tooltip("Distance of the aim point used for mouse-aim and the reticles.")]
        [SerializeField] float aimDistance = 600f;

        [Header("Direct mode")]
        [SerializeField] float chaseRotationSmoothing = 7f;
        [Range(0f, 1f)]
        [SerializeField] float rollFollow = 0.35f;

        [Header("Mouse aim")]
        [Tooltip("Degrees of aim per mouse count.")]
        [SerializeField] float mouseAimSensitivity = 0.1f;
        [SerializeField] float aimPitchLimit = 80f;

        [Header("Free look")]
        [SerializeField] float freeLookMouseSensitivity = 0.15f;
        [SerializeField] float stickLookSpeed = 160f;
        [SerializeField] float freeLookReturnSpeed = 5f;

        [Header("Death cam")]
        [Tooltip("While dead, the camera eases back to this multiple of the chase offset to frame the explosion.")]
        [SerializeField] float deathPullback = 3f;
        [SerializeField] float deathPullbackSpeed = 1.2f;

        [Header("Opening flyover")]
        [Tooltip("Where the flyover starts, from the middle of the takeoff file: ahead along the runway, out beside it (away from the runway), up.")]
        [SerializeField] Vector3 introStart = new(160f, 70f, 220f);
        [Tooltip("The bend of its path: it sweeps back along the file at this offset (same axes) before closing in behind the plane.")]
        [SerializeField] Vector3 introBend = new(120f, 90f, -40f);
        [Tooltip("Never closer than this (m) above the ground on the way.")]
        [SerializeField] float introGroundClearance = 15f;

        [Header("Field of view")]
        [SerializeField] float baseFov = 60f;
        [SerializeField] float topSpeedFov = 68f;
        [SerializeField] float boostFov = 78f;
        [SerializeField] float fovSmoothing = 4f;

        float _aimYaw, _aimPitch;          // world-space aim, pitch + = up
        float _lookYaw, _lookPitch;        // free-look offset from the base view
        Quaternion _chaseRotation = Quaternion.identity;
        Vector2 _stickLook;
        float _fov;
        float _deathBlend; // 0 = chase framing, 1 = fully pulled back
        float _aimScale = 1f, _lookScale = 1f, _fovOffset;
        bool _speedFov = true;
        bool _speedLinesOn = true;
        SpeedLines _speedLines;
        bool _lockToPlane;

        PlaneController _own; // the player's plane while spectating someone else

        float _introTime = -1f, _introLength; // the opening flyover's clock (real time); -1 = not playing
        Vector3 _introFocus, _introAlong, _introOut;

        public PlaneController Target => target;
        /// <summary>Following another plane (the player is out): a plain chase view, no mouse aim or lock to the plane.</summary>
        public bool Spectating => _own != null;
        /// <summary>The match's opening flyover is on (see <see cref="PlayIntro"/>).</summary>
        public bool PlayingIntro => _introTime >= 0f;
        public bool MouseAimMode { get; set; }
        public bool FreeLookHeld { get; set; }

        public Quaternion AimRotation => Quaternion.Euler(-_aimPitch, _aimYaw, 0f);
        public Vector3 AimPoint => target.transform.position + AimRotation * Vector3.forward * aimDistance;
        public Vector3 BoresightPoint => target.transform.position + target.transform.forward * aimDistance;

        void OnEnable()
        {
            GameSettings.Current.Changed += ReadSettings;
            ReadSettings();
            _fov = baseFov + _fovOffset;
            if (target != null)
            {
                target.Respawned += OnRespawned;
                SnapBehindTarget();
            }
        }

        void OnDisable()
        {
            GameSettings.Current.Changed -= ReadSettings;
            if (target != null)
                target.Respawned -= OnRespawned;
            _speedLines?.Stop();
        }

        void ReadSettings()
        {
            var s = GameSettings.Current.Data;
            _aimScale = s.mouseAimSensitivity;
            _lookScale = s.freeLookSensitivity;
            _fovOffset = s.fieldOfView - baseFov; // the speed and boost widening keep their offsets
            _speedFov = s.speedFov;
            _speedLinesOn = s.speedLines;
            _lockToPlane = s.cameraLockedToPlane;
        }

        public void SetTarget(PlaneController plane)
        {
            if (target != null)
                target.Respawned -= OnRespawned;
            target = plane;
            if (isActiveAndEnabled && target != null)
            {
                target.Respawned += OnRespawned;
                SnapBehindTarget();
            }
        }

        /// <summary>
        /// Follows <paramref name="plane"/> as a spectator (chase view, snapped behind it), or goes back to the player's
        /// own plane with null.
        /// </summary>
        public void Spectate(PlaneController plane)
        {
            if (plane == null || plane == (_own != null ? _own : target))
            {
                if (_own != null)
                {
                    var own = _own;
                    _own = null;
                    SetTarget(own);
                }
                return;
            }
            if (_own == null)
                _own = target;
            FreeLookHeld = false;
            _stickLook = Vector2.zero;
            if (plane != target)
                SetTarget(plane);
        }

        public void SetCinemachineCamera(CinemachineCamera cam) => cinemachineCamera = cam;

        /// <summary>
        /// The match's opening shot, over <paramref name="seconds"/> of real time (it runs while the game is frozen): from
        /// ahead of and beside the takeoff file centred on <paramref name="focus"/> (planes facing
        /// <paramref name="along"/>, the runway to their <paramref name="right"/>), the camera sweeps back along the file
        /// looking at it and closes in to the usual chase view behind the plane, where it hands over.
        /// </summary>
        public void PlayIntro(Vector3 focus, Vector3 along, Vector3 right, float seconds)
        {
            if (seconds <= 0f)
                return;
            _introFocus = focus;
            _introAlong = Vector3.ProjectOnPlane(along, Vector3.up).normalized;
            _introOut = -Vector3.ProjectOnPlane(right, Vector3.up).normalized;
            _introLength = seconds;
            _introTime = 0f;
        }

        /// <summary>A point <paramref name="offset"/> (out, up, along) from the takeoff file's middle.</summary>
        Vector3 IntroPoint(Vector3 offset) => _introFocus + _introOut * offset.x + Vector3.up * offset.y + _introAlong * offset.z;

        /// <summary>The flyover's pose, ending exactly on the chase pose (<paramref name="chasePosition"/>, looking at <paramref name="chaseLook"/>).</summary>
        void PoseIntro(Vector3 chasePosition, Vector3 chaseLook, Quaternion chaseRotation)
        {
            _introTime += Time.unscaledDeltaTime;
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_introTime / _introLength));
            // A bend from ahead of the file, back along it, to the chase pose; it looks at the file, then at the chase target.
            Vector3 a = IntroPoint(introStart), b = IntroPoint(introBend);
            Vector3 position = Vector3.Lerp(Vector3.Lerp(a, b, u), Vector3.Lerp(b, chasePosition, u), u);
            if (u < 1f && Physics.Raycast(position + Vector3.up * 500f, Vector3.down, out var ground, 520f, ~0, QueryTriggerInteraction.Ignore)
                && ground.rigidbody == null)
                position.y = Mathf.Max(position.y, ground.point.y + introGroundClearance * (1f - u));
            float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 1f, u));
            Vector3 look = Vector3.Lerp(_introFocus, chaseLook, settle);
            Quaternion rotation = Quaternion.Slerp(Quaternion.LookRotation(look - position, Vector3.up), chaseRotation, settle * settle);
            transform.SetPositionAndRotation(position, rotation);
            if (_introTime >= _introLength)
                _introTime = -1f;
        }

        /// <summary>Raw mouse movement this frame. Aims in mouse-aim mode, orbits while free look is held.</summary>
        public void AddMouseDelta(Vector2 delta)
        {
            if (FreeLookHeld)
            {
                _lookYaw += delta.x * freeLookMouseSensitivity * _lookScale;
                _lookPitch = Mathf.Clamp(_lookPitch + delta.y * freeLookMouseSensitivity * _lookScale, -70f, 70f);
            }
            else if (MouseAimMode)
            {
                _aimYaw += delta.x * mouseAimSensitivity * _aimScale;
                _aimPitch = Mathf.Clamp(_aimPitch + delta.y * mouseAimSensitivity * _aimScale, -aimPitchLimit, aimPitchLimit);
            }
        }

        /// <summary>Right-stick look (-1..1). Springs back when released.</summary>
        public void SetStickLook(Vector2 stick) => _stickLook = stick;

        /// <summary>Pulls the mouse-aim direction toward the plane's nose (used while flying with keys in mouse-aim mode).</summary>
        public void RecenterAim(float degreesPerSecond)
        {
            GetYawPitch(target.transform.forward, out float yaw, out float pitch);
            float step = degreesPerSecond * Time.deltaTime;
            _aimYaw = Mathf.MoveTowardsAngle(_aimYaw, yaw, step);
            _aimPitch = Mathf.MoveTowards(_aimPitch, pitch, step);
        }

        void OnRespawned(PlaneController _) => SnapBehindTarget();

        void SnapBehindTarget()
        {
            // The simulated pose, not the transform: while the plane is frozen (the countdown) an interpolated transform
            // can still hold where it was before the spawn, and mouse aim would then steer back to that heading at GO.
            Vector3 forward = target.Rotation * Vector3.forward;
            GetYawPitch(forward, out _aimYaw, out _aimPitch);
            _chaseRotation = Quaternion.LookRotation(forward, Vector3.up);
            _lookYaw = _lookPitch = 0f;
            _deathBlend = 0f;
        }

        static void GetYawPitch(Vector3 forward, out float yaw, out float pitch)
        {
            yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            pitch = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        void LateUpdate()
        {
            if (target == null)
                return;

            float dt = Time.deltaTime;
            // The drawn pose: a network correction glides instead of jerking the view (PlaneController.RenderPosition).
            Vector3 planePosition = target.RenderPosition;
            Quaternion planeRotation = target.RenderRotation;

            // Free look: stick or held button; otherwise spring back to center.
            if (_stickLook.sqrMagnitude > 0.01f)
            {
                _lookYaw = Mathf.Clamp(_lookYaw + _stickLook.x * stickLookSpeed * _lookScale * dt, -160f, 160f);
                _lookPitch = Mathf.Clamp(_lookPitch + _stickLook.y * stickLookSpeed * _lookScale * dt, -70f, 70f);
            }
            else if (!FreeLookHeld)
            {
                float k = 1f - Mathf.Exp(-freeLookReturnSpeed * dt);
                _lookYaw = Mathf.Lerp(_lookYaw, 0f, k);
                _lookPitch = Mathf.Lerp(_lookPitch, 0f, k);
            }

            Vector3 desiredUp = Vector3.Slerp(Vector3.up, planeRotation * Vector3.up, rollFollow);
            Quaternion chaseTarget = Quaternion.LookRotation(planeRotation * Vector3.forward, desiredUp);
            _chaseRotation = Quaternion.Slerp(_chaseRotation, chaseTarget, 1f - Mathf.Exp(-chaseRotationSmoothing * dt));

            if ((!MouseAimMode && !FreeLookHeld) || Spectating)
                GetYawPitch(target.Rotation * Vector3.forward, out _aimYaw, out _aimPitch); // keep in sync for switching modes (the simulated pose: see SnapBehindTarget)

            // Locked to the plane: the view is the plane's own orientation, so the camera spins with it.
            Quaternion baseView = Spectating ? _chaseRotation
                : _lockToPlane && target.IsAlive ? planeRotation
                : MouseAimMode ? AimRotation : _chaseRotation;
            if (_lockToPlane && !Spectating)
                _chaseRotation = planeRotation; // no swing-back when switching the setting off
            Quaternion view = baseView * Quaternion.Euler(-_lookPitch, _lookYaw, 0f);

            // The dead plane's transform stays where it died, so the camera holds on the explosion and backs away.
            float deathTarget = target.IsAlive ? 0f : 1f;
            _deathBlend = Mathf.Lerp(_deathBlend, deathTarget, 1f - Mathf.Exp(-deathPullbackSpeed * dt));
            float scale = (target.Stats != null ? target.Stats.visualScale : 1f) * Mathf.Lerp(1f, deathPullback, _deathBlend);
            Vector3 pivot = planePosition;
            Vector3 camPos = pivot + view * (offset * scale);
            Vector3 lookPoint = pivot + view * Vector3.forward * lookAheadDistance;
            Quaternion camRotation = Quaternion.LookRotation(lookPoint - camPos, view * Vector3.up);
            if (PlayingIntro)
                PoseIntro(camPos, lookPoint, camRotation);
            else
                transform.SetPositionAndRotation(camPos, camRotation);

            UpdateFov(dt);
            UpdateSpeedLines(dt);
        }

        /// <summary>Speed lines while the followed plane boosts or dives past top speed (not during the opening flyover).</summary>
        void UpdateSpeedLines(float dt)
        {
            _speedLines ??= new SpeedLines(transform);
            float want = PlayingIntro || !target.IsAlive ? 0f
                : SpeedLines.TargetStrength(target.NormalizedSpeed, target.IsBoosting, !target.IsGrounded, _speedLinesOn);
            _speedLines.Update(want, dt);
        }

        /// <summary>How strong the speed lines are now, 0..1 (for tests).</summary>
        public float SpeedLineStrength => _speedLines?.Strength ?? 0f;

        void UpdateFov(float dt)
        {
            if (cinemachineCamera == null)
                return;
            float targetFov = !_speedFov ? baseFov
                : target.IsBoosting ? boostFov
                : Mathf.Lerp(baseFov, topSpeedFov, Mathf.Clamp01(target.NormalizedSpeed));
            targetFov += _fovOffset;
            _fov = Mathf.Lerp(_fov, targetFov, 1f - Mathf.Exp(-fovSmoothing * dt));
            cinemachineCamera.Lens.FieldOfView = _fov;
        }
    }
}
