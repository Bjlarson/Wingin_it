using UnityEngine;
using UnityEngine.Rendering;
using WingingIt.Profile;

namespace WingingIt.Flight
{
    /// <summary>
    /// The cosmetic smoke trail (Phase 9, <see cref="TrailCatalog"/>): a thick, fading ribbon from the tail while a healthy
    /// plane flies. It stops on the ground and once the plane is Damaged or its engine is dead, so damage smoke always
    /// wins (art-direction.md, readability rules). In the shop, the parked hangar plane shows a still ribbon instead
    /// (<see cref="Preview"/>), since a trail needs motion to draw. Driven by <see cref="PlaneVisuals"/>.
    /// </summary>
    public sealed class PlaneTrail
    {
        /// <summary>Seconds a puff of trail lasts: with a plane at ~80 m/s, ~180 m of trail.</summary>
        public const float Lifetime = 2.2f;
        /// <summary>Width (m) at the tail and at the far end, for a class of visual scale 1.</summary>
        public const float StartWidth = 1.1f, EndWidth = 5f;
        /// <summary>Length (m) of the still preview ribbon in the hangar, for a class of visual scale 1.</summary>
        const float PreviewLength = 36f;
        /// <summary>A trail that starts again this far (m) from where it stopped (a respawn, a teleport) starts fresh.</summary>
        const float JumpDistance = 40f;

        readonly Transform _root;
        string _id = PlayerProfile.NoTrailId;
        TrailRenderer _trail;
        LineRenderer _ribbon;
        Vector3 _tail;
        float _scale = 1f;
        Color _team;
        bool _dirty = true;
        bool _emitting;
        Vector3 _stoppedAt;

        /// <param name="root">The plane's transform: the trail rides on it, not on a part that can break off.</param>
        public PlaneTrail(Transform root) => _root = root;

        /// <summary>The trail flown (an id from <see cref="TrailCatalog"/>; unknown ones fly none).</summary>
        public string Id
        {
            get => _id;
            set
            {
                value = string.IsNullOrEmpty(value) ? PlayerProfile.NoTrailId : value;
                if (value == _id)
                    return;
                _id = value;
                _dirty = true;
            }
        }

        /// <summary>Shows the still hangar ribbon while the plane is parked (the shop's preview).</summary>
        public bool Preview { get; set; }

        /// <summary>Whether the trail is streaming now (for tests).</summary>
        public bool IsEmitting => _emitting;

        /// <summary>
        /// Whether a trail streams: only from a flying plane that's still Healthy with its engine running, so it never
        /// hides or competes with damage smoke.
        /// </summary>
        public static bool ShouldEmit(bool alive, bool grounded, BodyDamageState state, bool engineDead) =>
            alive && !grounded && state == BodyDamageState.Healthy && !engineDead;

        /// <summary>Where the trail leaves the plane (plane space) and its class's visual scale.</summary>
        public void Place(Vector3 tailLocal, float scale)
        {
            _tail = tailLocal;
            _scale = Mathf.Max(0.1f, scale);
            _dirty = true;
        }

        /// <summary>Per frame, after the damage smoke: starts, stops and colours the trail.</summary>
        public void Update(bool emit, bool parked, Color team)
        {
            var trail = TrailCatalog.Current.Resolve(_id);
            bool none = trail.IsNone || TrailCatalog.Current.Material == null;
            if (team != _team)
            {
                _team = team;
                _dirty |= trail.teamTinted;
            }
            if (_dirty)
            {
                _dirty = false;
                if (none)
                    Drop();
                else
                    Style(trail);
            }
            if (none)
                return;

            emit &= _trail != null;
            if (emit != _emitting)
            {
                _emitting = emit;
                Vector3 here = _root.TransformPoint(_tail);
                if (emit && Vector3.Distance(here, _stoppedAt) > JumpDistance * _scale)
                    _trail.Clear(); // don't join the new trail onto the old one across a respawn
                if (!emit)
                    _stoppedAt = here;
                _trail.emitting = emit;
            }
            if (_ribbon != null)
                _ribbon.enabled = Preview && parked;
        }

        /// <summary>The plane is down: the trail stops and its last stretch drifts off on its own, as damage smoke does.</summary>
        public void Detach()
        {
            if (_trail == null)
                return;
            var go = _trail.gameObject;
            go.transform.SetParent(null, true);
            _trail.emitting = false;
            Object.Destroy(go, Lifetime);
            _trail = null;
            _emitting = false;
            _dirty = true; // a fresh one for the respawn
        }

        /// <summary>Back in the air after a respawn: nothing left over from the last life.</summary>
        public void Clear()
        {
            _trail?.Clear();
            _emitting = false;
            if (_trail != null)
                _trail.emitting = false;
        }

        void Style(TrailCatalog.Trail trail)
        {
            var material = TrailCatalog.Current.Material;
            var colors = Colors(trail, _team);
            var width = new AnimationCurve(new Keyframe(0f, StartWidth * _scale), new Keyframe(1f, EndWidth * _scale));

            if (_trail == null)
            {
                var go = new GameObject("CosmeticTrail");
                go.transform.SetParent(_root, false);
                _trail = go.AddComponent<TrailRenderer>();
                _trail.time = Lifetime;
                _trail.minVertexDistance = 1.5f;
                _trail.shadowCastingMode = ShadowCastingMode.Off;
                _trail.receiveShadows = false;
                _trail.autodestruct = false;
                _trail.emitting = _emitting = false;
                _trail.numCapVertices = 2;
            }
            _trail.transform.localPosition = _tail;
            _trail.sharedMaterial = material;
            _trail.colorGradient = colors;
            _trail.widthCurve = width;

            if (_ribbon == null)
            {
                var go = new GameObject("CosmeticTrailPreview");
                go.transform.SetParent(_root, false);
                _ribbon = go.AddComponent<LineRenderer>();
                _ribbon.useWorldSpace = false;
                _ribbon.shadowCastingMode = ShadowCastingMode.Off;
                _ribbon.receiveShadows = false;
                _ribbon.alignment = LineAlignment.View;
                _ribbon.numCapVertices = 2;
                _ribbon.enabled = false;
            }
            const int points = 12;
            _ribbon.positionCount = points;
            for (int i = 0; i < points; i++)
                _ribbon.SetPosition(i, _tail + Vector3.back * (PreviewLength * _scale * i / (points - 1)));
            _ribbon.sharedMaterial = material;
            _ribbon.colorGradient = colors;
            _ribbon.widthCurve = width;
        }

        /// <summary>The trail's colours, or for a team trail its fade over the team colour.</summary>
        public static Gradient Colors(TrailCatalog.Trail trail, Color team)
        {
            var source = trail.colors ?? new Gradient();
            if (!trail.teamTinted)
                return source;
            var alpha = source.alphaKeys;
            if (alpha == null || alpha.Length == 0)
                alpha = new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) };
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(team, 0f), new GradientColorKey(team, 1f) }, alpha);
            return g;
        }

        void Drop()
        {
            if (_trail != null)
                Object.Destroy(_trail.gameObject);
            if (_ribbon != null)
                Object.Destroy(_ribbon.gameObject);
            _trail = null;
            _ribbon = null;
            _emitting = false;
        }
    }
}
