using UnityEngine;
using WingingIt.Effects;

namespace WingingIt.World
{
    /// <summary>
    /// A supply drop's crate as drawn (Design/02-Mechanics/objectives.md#supply-drops-built-2026-11-01): a crate under a
    /// parachute, coming down, then on the ground with the canopy collapsed beside it and smoke rising to mark it. Only a
    /// picture: the match's <c>SupplyWorld</c> places it and decides who takes it, and it has no collider, so planes fly
    /// through it. Made from Resources/SupplyCrate.prefab (the editor's SupplyCrateBuilder), or a plain box without it.
    /// </summary>
    public class SupplyCrate : MonoBehaviour
    {
        /// <summary>Where <see cref="Spawn"/> loads the prefab from (a Resources path).</summary>
        public const string ResourcePath = "SupplyCrate";

        static readonly Color CanopyMain = new(1f, 0.78f, 0.18f);

        [Tooltip("The crate's parachute, origin where the risers meet, over the crate.")]
        [SerializeField] PilotParachute parachute;
        [Tooltip("Height of the parachute's origin over the crate's foot (m).")]
        [SerializeField] float riserHeight = 2.15f;

        VfxEffect _smoke;
        float _age;
        bool _landed;
        static SupplyCrate s_prefab;
        static bool s_looked;

        public PilotParachute Parachute => parachute;
        public bool Landed => _landed;

        public void Configure(PilotParachute chute, float risers)
        {
            parachute = chute;
            riserHeight = risers;
        }

        /// <summary>A crate at <paramref name="position"/> (its foot), from the prefab or, without one, a plain box.</summary>
        public static SupplyCrate Spawn(Vector3 position)
        {
            if (!s_looked)
            {
                s_looked = true;
                s_prefab = Resources.Load<SupplyCrate>(ResourcePath);
            }
            SupplyCrate crate;
            if (s_prefab != null)
                crate = Instantiate(s_prefab, position, Quaternion.identity);
            else
            {
                var root = new GameObject("Supply Crate");
                root.transform.position = position;
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(box.GetComponent<Collider>()); // never a hitbox or an obstacle
                box.transform.SetParent(root.transform, false);
                box.transform.localPosition = Vector3.up * 0.9f;
                box.transform.localScale = Vector3.one * 1.8f;
                crate = root.AddComponent<SupplyCrate>();
            }
            crate.name = "Supply Crate";
            if (crate.parachute != null)
            {
                crate.parachute.SetPattern(CanopyPattern.Stripes);
                crate.parachute.SetColors(CanopyMain, Color.white);
            }
            crate.Place(position, false, 0f);
            return crate;
        }

        /// <summary>
        /// Puts the crate's foot at <paramref name="position"/>, <paramref name="age"/> seconds after it appeared: the
        /// canopy blooms over the first seconds and breathes while it falls; <paramref name="landed"/>, it lies collapsed
        /// and the smoke starts.
        /// </summary>
        public void Place(Vector3 position, bool landed, float age)
        {
            transform.position = position;
            _age = age;
            if (landed != _landed)
            {
                _landed = landed;
                _smoke?.Stop();
                _smoke = landed ? Vfx.Attach(VfxKind.DebrisSmoke, transform, Vector3.up * 2f, 1.5f) : null;
            }
            if (parachute == null)
                return;
            var chute = parachute.transform;
            if (_landed)
            {
                // Collapsed flat on the ground beside the crate, downwind.
                chute.localPosition = new Vector3(0f, 0.1f, 5f);
                chute.localRotation = Quaternion.Euler(6f, 0f, 0f);
                chute.localScale = new Vector3(1.2f, 0.12f, 1.2f);
                return;
            }
            chute.localPosition = Vector3.up * riserHeight;
            chute.localRotation = Quaternion.Euler(0f, _age * 6f, 0f); // a slow turn under the canopy
            parachute.SetOpen(Mathf.Clamp01(_age / 2.5f), _age);
        }

        void OnDestroy() => _smoke?.Stop();
    }
}
