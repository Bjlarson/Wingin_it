using System;
using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.Flight
{
    /// <summary>
    /// Wing-mounted machine guns. Holding <see cref="FlightInput.FireGuns"/> fires straight-flying bullets from every
    /// muzzle whose wing is still intact, so a lost wing halves the firepower. Bullets are simulated in FixedUpdate,
    /// swept as small spheres, and damage the part they hit through <see cref="PlaneHealth"/>.
    /// Ammo is unlimited; holding the trigger builds heat until the guns lock up for a moment.
    /// With a Critical body (<see cref="BodyDamageState"/>) the guns can also jam for a moment while firing.
    /// On a network client (<see cref="SimRole"/> not Authority) the bullets are only for show: they stop at what they
    /// hit but damage nothing, and spark only off the ground; the server's hits come back through
    /// <see cref="ReportServerHit"/>. Jams, and someone else's trigger, come from the server (<see cref="ApplyServerState"/>).
    /// </summary>
    [DefaultExecutionOrder(10)] // after PlaneController, so shots leave from this step's pose
    [RequireComponent(typeof(PlaneController))]
    public class PlaneGuns : MonoBehaviour
    {
        const int MaxShotsPerStep = 8;
        static readonly RaycastHit[] HitBuffer = new RaycastHit[16];
        static readonly List<RewoundPlane> RewoundBuffer = new();
        static GunStats _fallbackStats;

        [Tooltip("Bullet spawn points. Each sits under the wing PlanePart that carries it; a lost wing silences its guns.")]
        [SerializeField] Transform[] muzzles;
        [Tooltip("The placeholder tracer box, when there's no tracer model.")]
        [SerializeField] Material tracerMaterial;
        [Tooltip("The tracer model (ArtSource/Weapons), a unit box scaled by GunStats' tracer width and length.")]
        [SerializeField] ProjectileVisuals.WeaponModel tracerModel;
        [Tooltip("Shown at a muzzle for a moment per shot. Unset: no flash.")]
        [SerializeField] ProjectileVisuals.WeaponModel muzzleFlashModel;
        [SerializeField, Min(0f)] float muzzleFlashSize = 1.1f;

        struct Bullet
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float TimeLeft;
            public Transform Tracer;
        }

        PlaneController _plane;
        PlaneHealth _health;
        PlanePart[] _muzzleParts;
        ProjectileVisuals.MuzzleFlash[] _flashes;
        readonly List<Bullet> _bullets = new();
        readonly Stack<Transform> _tracerPool = new();
        Transform _tracerRoot;
        float _shotCooldown;
        float _coolDelay;
        float _jamTimeLeft;
        int _nextMuzzle;
        bool _serverFiring, _serverJammed, _serverOverheated;
        PlaneCast _castRewound;

        /// <summary>Raised once per bullet fired.</summary>
        public event Action<PlaneGuns> Fired;
        /// <summary>Raised when the guns jam.</summary>
        public event Action<PlaneGuns> Jammed;
        /// <summary>Raised when one of our bullets damages another plane.</summary>
        public event Action<PlaneGuns, PlaneHealth, PartDamageInfo> HitPlane;

        public PlaneController Plane => _plane;
        public GunStats Stats => _plane.Stats != null && _plane.Stats.guns != null ? _plane.Stats.guns : FallbackStats();
        /// <summary>0..1; at 1 the guns overheat.</summary>
        public float Heat { get; private set; }
        public bool IsOverheated { get; private set; }
        /// <summary>Jammed by Critical body damage; clears on its own after <see cref="GunStats.jamDuration"/>.</summary>
        public bool IsJammed => _jamTimeLeft > 0f;
        /// <summary>Trigger held and guns actually shooting.</summary>
        public bool IsFiring { get; private set; }
        /// <summary>False while the match has weapons off (<see cref="PlaneController.WeaponsOff"/>).</summary>
        public bool IsEquipped => !_plane.WeaponsOff;
        public int GunCount => muzzles != null ? muzzles.Length : 0;
        /// <summary>Network client: bullets that hit a plane here, which only the server could make count.</summary>
        public int PredictedHits { get; private set; }
        /// <summary>
        /// Network server: tests our bullets against other planes where our pilot saw them (lag compensation). Unset,
        /// they're tested where the planes are.
        /// </summary>
        public IHitRewind Rewind { get; set; }

        /// <summary>Guns on wings that haven't been shot off.</summary>
        public int ActiveGunCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < GunCount; i++)
                    if (IsGunActive(i))
                        count++;
                return count;
            }
        }

        void Awake()
        {
            _plane = GetComponent<PlaneController>();
            _health = GetComponent<PlaneHealth>();
            _muzzleParts = new PlanePart[GunCount];
            for (int i = 0; i < GunCount; i++)
            {
                _muzzleParts[i] = muzzles[i] != null ? muzzles[i].GetComponentInParent<PlanePart>() : null;
                if (muzzles[i] == null)
                    Debug.LogError($"{name}: gun {i} has no muzzle", this);
            }
            _tracerRoot = new GameObject($"{name} Bullets").transform;
            _flashes = new ProjectileVisuals.MuzzleFlash[GunCount];
            for (int i = 0; i < GunCount; i++)
                _flashes[i] = ProjectileVisuals.CreateFlash(muzzles[i], muzzleFlashModel, Vector3.zero, muzzleFlashSize);
        }

        void OnEnable()
        {
            _plane.Respawned += OnPlaneReset;
            _plane.StatsChanged += OnPlaneReset;
        }

        void OnDisable()
        {
            _plane.Respawned -= OnPlaneReset;
            _plane.StatsChanged -= OnPlaneReset;
        }

        void OnDestroy()
        {
            if (_tracerRoot != null)
                Destroy(_tracerRoot.gameObject);
        }

        void OnPlaneReset(PlaneController _)
        {
            Heat = 0f;
            IsOverheated = false;
            _shotCooldown = 0f;
            _jamTimeLeft = 0f;
            _serverFiring = _serverJammed = _serverOverheated = false;
            foreach (var flash in _flashes)
                flash?.Hide();
        }

        /// <summary>
        /// Network client: the guns as the server last had them. Someone else's plane takes it whole (its trigger
        /// included). Our own predicts its trigger and heat from its own input, so it only takes the server's jams and
        /// overheats and any heat that has drifted.
        /// </summary>
        public void ApplyServerState(float heat, bool overheated, bool jammed, bool firing)
        {
            if (_plane.Role == SimRole.Interpolated)
            {
                Heat = heat;
                IsOverheated = overheated;
                _serverFiring = firing;
                return;
            }
            if (Mathf.Abs(heat - Heat) > 0.1f)
                Heat = heat;
            // Only as each starts there: the snapshots saying so arrive late, after ours may have cleared already.
            if (overheated && !_serverOverheated)
                IsOverheated = true;
            _serverOverheated = overheated;
            if (jammed && !_serverJammed && !IsJammed)
            {
                _jamTimeLeft = Stats.jamDuration;
                Jammed?.Invoke(this);
            }
            _serverJammed = jammed;
        }

        /// <summary>Network client: the server says one of our bullets hit <paramref name="target"/>.</summary>
        public void ReportServerHit(PlaneHealth target, PartDamageInfo info) => HitPlane?.Invoke(this, target, info);

        bool IsGunActive(int i) => muzzles[i] != null && (_muzzleParts[i] == null || !_muzzleParts[i].IsDestroyed);

        /// <summary>
        /// Where to point the nose to hit <paramref name="target"/> (the lead pipper). False if it's out of range
        /// or can't be caught. Uses the interpolated transforms, so it's smooth to draw every frame.
        /// </summary>
        public bool TryGetLeadPoint(PlaneController target, out Vector3 leadPoint, out float distance)
        {
            var s = Stats;
            Vector3 targetPos = target.transform.position;
            distance = Vector3.Distance(transform.position, targetPos);
            return Ballistics.TryLeadPoint(transform.position, _plane.Velocity, targetPos, target.Velocity,
                s.bulletSpeed, s.bulletLifetime, out leadPoint, out _);
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            var s = Stats;
            StepBullets(dt);
            UpdateTrigger(s, dt);
        }

        void UpdateTrigger(GunStats s, float dt)
        {
            int guns = ActiveGunCount;
            bool trigger = _plane.Role == SimRole.Interpolated ? _serverFiring : _plane.CurrentInput.FireGuns;
            bool wantsFire = _plane.IsAlive && IsEquipped && trigger;
            if (_jamTimeLeft > 0f)
                _jamTimeLeft -= dt;
            IsFiring = wantsFire && !IsOverheated && !IsJammed && guns > 0;

            if (IsFiring && _plane.Role == SimRole.Authority && _health != null && _health.BodyState == BodyDamageState.Critical &&
                UnityEngine.Random.value < s.criticalJamChancePerSecond * dt)
            {
                _jamTimeLeft = s.jamDuration;
                IsFiring = false;
                Jammed?.Invoke(this);
            }

            if (IsFiring)
            {
                Heat = Mathf.Min(1f, Heat + s.heatPerSecond * dt);
                _coolDelay = s.coolDelay;

                float interval = 1f / (s.roundsPerSecondPerGun * guns);
                _shotCooldown -= dt;
                int shots = 0;
                while (_shotCooldown <= 0f && shots++ < MaxShotsPerStep)
                {
                    // Shots fired earlier within this step have already travelled a little.
                    FireOne(s, -_shotCooldown);
                    _shotCooldown += interval;
                }
                if (_shotCooldown < 0f)
                    _shotCooldown = 0f;

                if (Heat >= 1f)
                    IsOverheated = true;
            }
            else
            {
                _shotCooldown = Mathf.Max(0f, _shotCooldown - dt);
                if (_coolDelay > 0f)
                    _coolDelay -= dt;
                else
                    Heat = Mathf.Max(0f, Heat - s.coolPerSecond * dt);
                if (IsOverheated && Heat <= s.overheatRecoverAt)
                    IsOverheated = false;
            }
        }

        void FireOne(GunStats s, float age)
        {
            int muzzle = NextActiveMuzzle();
            if (muzzle < 0)
                return;

            // The transform is interpolated, so place the muzzle on the simulated pose instead.
            Vector3 local = transform.InverseTransformPoint(muzzles[muzzle].position);
            Vector3 origin = _plane.Position + _plane.Rotation * local;
            Vector3 forward = _plane.Rotation * Vector3.forward;

            Vector3 convergence = _plane.Position + forward * s.convergenceDistance;
            Vector3 dir = (convergence - origin).normalized;
            if (s.spreadAngle > 0f)
            {
                Vector3 axis = Vector3.Cross(dir, UnityEngine.Random.onUnitSphere);
                if (axis.sqrMagnitude > 1e-4f)
                    dir = Quaternion.AngleAxis(UnityEngine.Random.Range(0f, s.spreadAngle), axis.normalized) * dir;
            }

            var bullet = new Bullet
            {
                Position = origin,
                Velocity = dir * s.bulletSpeed + _plane.Velocity,
                TimeLeft = s.bulletLifetime,
                Tracer = GetTracer(s),
            };
            _flashes[muzzle]?.Show();
            Fired?.Invoke(this);

            if (age > 0f && !Step(ref bullet, age))
                ReleaseTracer(bullet.Tracer);
            else
                _bullets.Add(bullet);
        }

        int NextActiveMuzzle()
        {
            for (int n = 0; n < GunCount; n++)
            {
                int i = (_nextMuzzle + n) % GunCount;
                if (IsGunActive(i))
                {
                    _nextMuzzle = i + 1;
                    return i;
                }
            }
            return -1;
        }

        void StepBullets(float dt)
        {
            for (int i = _bullets.Count - 1; i >= 0; i--)
            {
                var b = _bullets[i];
                if (Step(ref b, dt))
                {
                    _bullets[i] = b;
                }
                else
                {
                    ReleaseTracer(b.Tracer);
                    _bullets.RemoveAt(i);
                }
            }
        }

        /// <summary>Moves one bullet. Returns false once it hits something or expires.</summary>
        bool Step(ref Bullet b, float dt)
        {
            Vector3 move = b.Velocity * dt;
            float distance = move.magnitude;
            if (distance > 1e-4f && TryHit(b.Position, move / distance, distance, out var hit))
            {
                OnBulletHit(hit);
                return false;
            }
            b.Position += move;
            b.TimeLeft -= dt;
            return b.TimeLeft > 0f;
        }

        bool TryHit(Vector3 origin, Vector3 dir, float distance, out RaycastHit best)
        {
            best = default;
            float radius = Stats.bulletRadius;
            bool found = TryHitNow(origin, dir, distance, radius, null, out best);
            if (CombatTuning.HitboxPad > 0f && TryPaddedPlaneHit(origin, dir, radius + CombatTuning.HitboxPad, found ? best.distance : distance, null, out var padded))
            {
                best = padded;
                found = true;
            }
            if (Rewind != null && TryRewoundHit(origin, dir, found ? best.distance : distance, radius, out var rewound))
            {
                best = rewound;
                found = true;
            }
            return found;
        }

        /// <summary>The bullet's path tested against each rewound plane as the shooter saw it (<see cref="HitRewind.CastRewound"/>).</summary>
        bool TryRewoundHit(Vector3 origin, Vector3 dir, float distance, float radius, out RaycastHit best) =>
            HitRewind.CastRewound(Rewind, origin, dir, distance, HitRewind.PlaneReach + radius + CombatTuning.HitboxPad,
                RewoundBuffer, _castRewound ??= CastAgainst, out best);

        /// <summary>One rewound plane's hitboxes only, padded when the Big hitbox test is on.</summary>
        bool CastAgainst(Vector3 origin, Vector3 dir, float distance, PlaneController only, out RaycastHit hit)
        {
            float radius = Stats.bulletRadius;
            bool found = TryHitNow(origin, dir, distance, radius, only, out hit);
            if (CombatTuning.HitboxPad > 0f && TryPaddedPlaneHit(origin, dir, radius + CombatTuning.HitboxPad, found ? hit.distance : distance, only, out var padded))
            {
                hit = padded;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// A cast against the world as it is. With <paramref name="only"/> it counts nothing but that plane; without, it
        /// counts everything but our own plane and the planes <see cref="Rewind"/> tests rewound.
        /// </summary>
        bool TryHitNow(Vector3 origin, Vector3 dir, float distance, float radius, PlaneController only, out RaycastHit best)
        {
            best = default;
            int count = radius > 0f
                ? Physics.SphereCastNonAlloc(origin, radius, dir, HitBuffer, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                : Physics.RaycastNonAlloc(origin, dir, HitBuffer, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            bool found = false;
            for (int i = 0; i < count; i++)
            {
                var hit = HitBuffer[i];
                if (hit.collider.transform.IsChildOf(transform) || !Counts(hit.collider, only))
                    continue; // our own plane, or one tested elsewhere
                if (hit.distance <= 0f)
                    hit.point = origin; // started inside it (the target moved into the bullet)
                if (!found || hit.distance < best.distance)
                {
                    best = hit;
                    found = true;
                }
            }
            return found;
        }

        bool Counts(Collider collider, PlaneController only) => HitRewind.Counts(Rewind, collider, only);

        /// <summary>The Big hitbox test: a fatter cast that only counts plane parts, nearer than anything the real one hit.</summary>
        bool TryPaddedPlaneHit(Vector3 origin, Vector3 dir, float radius, float distance, PlaneController only, out RaycastHit best)
        {
            best = default;
            int count = Physics.SphereCastNonAlloc(origin, radius, dir, HitBuffer, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                var hit = HitBuffer[i];
                if (hit.collider.transform.IsChildOf(transform) || !PlanePart.TryGetFromCollider(hit.collider, out _) || !Counts(hit.collider, only))
                    continue;
                if (hit.distance <= 0f)
                    hit.point = origin;
                if (!found || hit.distance < best.distance)
                {
                    best = hit;
                    found = true;
                }
            }
            return found;
        }

        void OnBulletHit(RaycastHit hit)
        {
            var health = hit.collider.GetComponentInParent<PlaneHealth>();
            if (_plane.Role != SimRole.Authority)
            {
                if (health != null)
                    PredictedHits++;
                else
                    Explosions.PlayBulletHit(hit, null);
                return;
            }
            if (health != null && PlanePart.TryGetFromCollider(hit.collider, out var part))
            {
                Explosions.PlayBulletHit(hit, health); // before the damage: a killing shot still sparks, not glances
                float taken = health.ApplyDamage(part, Stats.damage, hit.point, _plane);
                if (taken > 0f)
                    HitPlane?.Invoke(this, health, new PartDamageInfo(part, taken, hit.point, _plane));
            }
            else
            {
                Explosions.PlayBulletHit(hit, null);
            }
        }

        // ------------------------------------------------------------------ tracers and muzzle flashes

        void LateUpdate()
        {
            foreach (var flash in _flashes)
                flash?.Tick(Time.deltaTime);

            // Extrapolate from the last physics step so tracers move smoothly every frame.
            float ahead = Time.time - Time.fixedTime;
            foreach (var b in _bullets)
            {
                if (b.Tracer == null)
                    continue;
                b.Tracer.SetPositionAndRotation(b.Position + b.Velocity * ahead, Quaternion.LookRotation(b.Velocity));
            }
        }

        Transform GetTracer(GunStats s)
        {
            if (tracerMaterial == null && !tracerModel.IsSet)
                return null;
            Transform t = _tracerPool.Count > 0 ? _tracerPool.Pop() : CreateTracer();
            t.localScale = new Vector3(s.tracerWidth, s.tracerWidth, s.tracerLength);
            t.gameObject.SetActive(true);
            return t;
        }

        Transform CreateTracer()
        {
            if (tracerModel.IsSet)
                return ProjectileVisuals.MeshObject("Tracer", _tracerRoot, tracerModel).transform;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Tracer";
            DestroyImmediate(go.GetComponent<Collider>()); // never let a plane's sweep hit it
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = tracerMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.transform.SetParent(_tracerRoot, false);
            return go.transform;
        }

        void ReleaseTracer(Transform tracer)
        {
            if (tracer == null)
                return;
            tracer.gameObject.SetActive(false);
            _tracerPool.Push(tracer);
        }

        static GunStats FallbackStats()
        {
            if (_fallbackStats == null)
                _fallbackStats = ScriptableObject.CreateInstance<GunStats>();
            return _fallbackStats;
        }
    }
}
