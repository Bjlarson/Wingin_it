using UnityEngine;
using WingingIt.Flight;
using WingingIt.World;

namespace WingingIt.Net
{
    /// <summary>
    /// Flies an unattended test client's plane (<c>-autopilot</c>): a wide, weaving circuit round the middle of the map
    /// that climbs and dives, with a boost now and then, so its prediction gets turns, speed changes and the odd stall
    /// to keep up with. Each client flies a little behind the one before it, so test screenshots catch the others.
    /// </summary>
    [RequireComponent(typeof(PlaneController))]
    public class NetTestPilot : MonoBehaviour
    {
        [SerializeField] float radius = 700f;
        [SerializeField] float height = 280f;
        [SerializeField] float lapSeconds = 70f;

        PlaneController _plane;
        float _phase;

        void Awake() => _plane = GetComponent<PlaneController>();

        void Start()
        {
            var net = NetSession.Instance != null ? NetSession.Instance.Network : null;
            _phase = net != null ? net.LocalClientId * 0.12f : 0f; // ~85 m apart round the circuit
        }

        void Update()
        {
            if (!_plane.IsAlive)
                return;
            var boundary = FlightBoundary.Active;
            Vector3 center = boundary != null ? boundary.Center : Vector3.zero;
            // On the server's clock, so every client's circuit lines up.
            var net = NetSession.Instance != null ? NetSession.Instance.Network : null;
            float t = net != null && net.IsListening ? (float)net.ServerTime.Time : Time.time;
            float angle = _phase + t / lapSeconds * Mathf.PI * 2f;
            float weave = Mathf.Sin(t * 0.45f) * 160f;
            var target = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (radius + weave);
            var terrain = Terrain.activeTerrain;
            float ground = terrain != null ? Mathf.Max(0f, terrain.SampleHeight(target) + terrain.transform.position.y) : 0f;
            target.y = ground + height + Mathf.Sin(t * 0.3f) * 120f;

            FlightAutopilot.SteerTowards(_plane.Position, _plane.Rotation, target, 3f, 15f,
                out float pitch, out float yaw, out float roll);
            _plane.SetInput(new FlightInput
            {
                Pitch = pitch,
                Yaw = yaw,
                Roll = roll,
                Throttle = Mathf.Sin(t * 0.21f),
                Boost = Mathf.Repeat(t, 17f) < 2.5f,
                Style = ControlStyle.AutoLevel,
            });
        }
    }
}
