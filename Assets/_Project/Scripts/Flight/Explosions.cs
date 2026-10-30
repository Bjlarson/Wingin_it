using System.Collections.Generic;
using UnityEngine;
using WingingIt.Effects;

namespace WingingIt.Flight
{
    /// <summary>Blast helpers shared by rockets, missiles and bombs, and the impact effects every weapon plays.</summary>
    public static class Explosions
    {
        static readonly Collider[] Buffer = new Collider[64];

        /// <summary>
        /// Adds every plane with a hitbox inside the blast to <paramref name="results"/>, mapped to the distance from
        /// <paramref name="point"/> to its nearest hitbox (keeping any smaller distance already there). Planes under
        /// <paramref name="ignore"/> (the shooter) are skipped.
        /// </summary>
        public static void FindPlanesInRadius(Vector3 point, float radius, Transform ignore, Dictionary<PlaneHealth, float> results)
        {
            if (radius <= 0f)
                return;
            int count = Physics.OverlapSphereNonAlloc(point, radius, Buffer, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var col = Buffer[i];
                if ((ignore != null && col.transform.IsChildOf(ignore)) || !PlanePart.TryGetFromCollider(col, out _))
                    continue;
                var health = col.GetComponentInParent<PlaneHealth>();
                if (health == null)
                    continue;
                float d = Vector3.Distance(point, col.ClosestPoint(point));
                if (!results.TryGetValue(health, out float best) || d < best)
                    results[health] = d;
            }
        }

        /// <summary>
        /// Splash damage <paramref name="distance"/> m from the center: full at the center, falling linearly to
        /// <paramref name="falloffMin"/> × damage at the edge, zero outside.
        /// </summary>
        public static float SplashDamageAt(float damage, float radius, float falloffMin, float distance)
        {
            if (damage <= 0f || distance > radius)
                return 0f;
            float t = radius > 0f ? Mathf.Clamp01(distance / radius) : 0f;
            return damage * Mathf.Lerp(1f, falloffMin, t);
        }

        /// <summary>
        /// The blast effect for ordnance bursting at <paramref name="point"/> on <paramref name="surface"/> (null: in the air,
        /// a plane: in the air too), sized to its splash radius: a fireball in the air, a fireball with dust and flying dirt
        /// on the ground, a splash on the sea.
        /// </summary>
        public static void PlayBlast(Vector3 point, Collider surface, float splashRadius)
        {
            var kind = ClassifyBlast(surface, point, out var ground);
            PlayBlast(point, kind, ground, splashRadius);
        }

        /// <summary>What a blast at <paramref name="point"/> on <paramref name="surface"/> went off on (see <see cref="PlayBlast(Vector3, Collider, float)"/>).</summary>
        public static BlastSurface ClassifyBlast(Collider surface, Vector3 point, out GroundSurface ground)
        {
            ground = GroundSurface.None;
            if (surface == null || PlanePart.TryGetFromCollider(surface, out _))
                return BlastSurface.Air;
            if (PlaneController.IsWater(surface))
                return BlastSurface.Water;
            ground = EffectsSurface.Classify(surface, point);
            return BlastSurface.Ground;
        }

        /// <summary>The blast effect for a surface already worked out (a network client draws the server's blasts this way).</summary>
        public static void PlayBlast(Vector3 point, BlastSurface surface, GroundSurface ground, float splashRadius)
        {
            switch (surface)
            {
                case BlastSurface.Water:
                    Vfx.Play(VfxKind.WaterSplash, point, splashRadius / 14f);
                    Vfx.Play(VfxKind.ExplosionAir, point, splashRadius / 14f);
                    break;
                case BlastSurface.Ground:
                    PlayGround(point, ground, splashRadius / 12f);
                    break;
                default:
                    Vfx.Play(VfxKind.ExplosionAir, point, splashRadius / 7f);
                    break;
            }
        }

        /// <summary>
        /// The plane a blast is drawn beside on network clients: <paramref name="direct"/> if it hit one, else the nearest
        /// in <paramref name="splash"/> (null: none).
        /// </summary>
        public static PlaneController BlastAnchor(PlaneHealth direct, Dictionary<PlaneHealth, float> splash)
        {
            if (direct != null)
                return direct.Plane;
            PlaneHealth nearest = null;
            float best = float.MaxValue;
            foreach (var (health, distance) in splash)
                if (distance < best)
                {
                    best = distance;
                    nearest = health;
                }
            return nearest != null ? nearest.Plane : null;
        }

        /// <summary>A ground blast whose dust and dirt take the colour of <paramref name="ground"/> (sand on a beach, soil on grass).</summary>
        public static void PlayGround(Vector3 point, GroundSurface ground, float scale)
        {
            var effect = Vfx.Play(VfxKind.ExplosionGround, point, scale);
            if (effect == null || ground is GroundSurface.None or GroundSurface.Water)
                return;
            Color color = EffectsSurface.Color(ground);
            effect.SetColor("Dust", color);
            effect.SetColor("Dirt", VfxEffect.Shade(color, 0.75f));
        }

        /// <summary>A bullet or shell hitting <paramref name="hit"/>: sparks off a plane, a glance off the repair bubble, dust off the ground, spray off the sea.</summary>
        public static void PlayBulletHit(RaycastHit hit, PlaneHealth plane, float scale = 1f)
        {
            if (plane != null)
            {
                // The repair bubble turns hits away entirely; the Armor Shield ripples on its own (PlaneAbility).
                Vfx.Play(plane.IsInvulnerable ? VfxKind.ShieldHit : VfxKind.BulletHitPlane, hit.point, scale);
            }
            else if (PlaneController.IsWater(hit.collider))
            {
                Vfx.Play(VfxKind.BulletHitWater, hit.point, scale);
            }
            else
            {
                var effect = Vfx.Play(VfxKind.BulletHitGround, hit.point, Quaternion.FromToRotation(Vector3.up, hit.normal), scale);
                var ground = effect != null ? EffectsSurface.Classify(hit.collider, hit.point) : GroundSurface.None;
                if (ground != GroundSurface.None)
                    effect.SetColor("Dust", EffectsSurface.Color(ground));
            }
        }
    }
}
