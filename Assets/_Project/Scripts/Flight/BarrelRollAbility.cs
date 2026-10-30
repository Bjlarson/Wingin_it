using UnityEngine;

namespace WingingIt.Flight
{
    /// <summary>
    /// Fighter: a quick full roll that shakes off every missile chasing the plane and resets every lock on it.
    /// Rolls toward the stick (right with no roll input). On a network client the server shakes the missiles and locks.
    /// </summary>
    [CreateAssetMenu(menuName = "Winging It/Abilities/Barrel Roll", fileName = "BarrelRoll")]
    public class BarrelRollAbility : AbilityStats
    {
        public BarrelRollAbility()
        {
            displayName = "Barrel Roll";
            duration = 0.8f;
            cooldown = 10f;
        }

        public override void Begin(PlaneAbility ability)
        {
            var plane = ability.Plane;
            float direction = plane.CurrentInput.Roll < -0.1f ? -1f : 1f;
            plane.StartBarrelRoll(direction * 360f / duration, duration);
            if (plane.Role == SimRole.Authority)
                PlaneMissiles.BreakLocksOn(plane);
        }

        /// <summary>The roll itself is in the plane's state; the locks were broken the first time.</summary>
        public override void Resume(PlaneAbility ability) { }

        public override void End(PlaneAbility ability) => ability.Plane.StopBarrelRoll();
    }
}
