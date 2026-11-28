namespace WingingIt.Effects
{
    /// <summary>Every effect in the VFX pack (Design/03-Art/final-asset-list.md, Pack 8). One prefab each in <see cref="VfxLibrary"/>.</summary>
    public enum VfxKind
    {
        // One-shots
        /// <summary>
        /// A plane shot down in mid-air, the default blast: a cartoon burst of ink-outlined white clouds, little stars, a
        /// shock ring and a comic word picked at random (BOOM!, POP!, POW!, BANG!). No fire: that's <see cref="BlastFireball"/>.
        /// </summary>
        ExplosionPlane,
        /// <summary>A rocket or missile bursting in the air (or on a plane). Scaled by the blast's size.</summary>
        ExplosionAir,
        /// <summary>A blast on the ground: fireball, dust ring, flying dirt and a smoke column. Bombs, rockets, crashes.</summary>
        ExplosionGround,
        /// <summary>An AA shell bursting: a cluster of black flak puffs.</summary>
        FlakBurst,
        /// <summary>A bullet hitting a plane: sparks, a hit flash, metal chips.</summary>
        BulletHitPlane,
        /// <summary>A bullet hitting the ground or a building: sparks, a dust puff, chips.</summary>
        BulletHitGround,
        /// <summary>A bullet or shell hitting the sea: a little spray.</summary>
        BulletHitWater,
        /// <summary>Something big hitting the sea (a ditched plane, a bomb): a crown and spray.</summary>
        WaterSplash,
        /// <summary>A part tearing off: sparks, a puff of smoke, chips.</summary>
        PartDetach,
        /// <summary>Tyre smoke where a wheel touches down.</summary>
        Touchdown,
        /// <summary>A shimmer of sparkles round a plane that just spawned.</summary>
        RespawnShimmer,
        /// <summary>A hit glancing off a shield: sparkles and a ripple.</summary>
        ShieldHit,

        // Looping emitters (attached, then stopped)
        /// <summary>Grey wisps from a Damaged plane.</summary>
        DamageSmokeLight,
        /// <summary>Thick black smoke from a Critical plane or a dead engine.</summary>
        DamageSmokeHeavy,
        /// <summary>Flames trailing a Critical plane or a burning wreck.</summary>
        DamageFire,
        /// <summary>A tall column of black smoke rising off a wreck on the ground.</summary>
        WreckSmoke,
        /// <summary>Smoke behind a tumbling broken-off part.</summary>
        DebrisSmoke,
        /// <summary>The puffy white trail behind a missile or rocket.</summary>
        MissileTrail,
        /// <summary>Wrenches and sparkles rising from a plane being repaired.</summary>
        RepairSparkles,
        /// <summary>
        /// Dust, dirt or sea mist kicked up under a low, fast plane: trails under each wing and a cluster under the nose,
        /// tinted and tuned live by <see cref="Flight.GroundKickup"/>. Droplets only over water.
        /// </summary>
        GroundKickup,
        /// <summary>
        /// Foam behind a boat under way: a trail of puffs left on the water, spreading as they go, and spray pushed out
        /// to the sides. Started and stopped by <see cref="World.BoatRoute"/>.
        /// </summary>
        BoatWake,

        // Cosmetic shoot-down blasts (Phase 9, Profile/ExplosionCatalog): one-shots played in place of ExplosionPlane.
        // Appended here, not with the other one-shots, so the kinds saved in older assets keep their numbers.
        /// <summary>A burst of paper confetti in every colour, a pastel puff and a "POP!".</summary>
        BlastConfetti,
        /// <summary>A big round cartoon cloud of white and pastel puffs, sparkles and a "POOF!". No fire.</summary>
        BlastPoof,
        /// <summary>Three firework shells of coloured stars bursting one after another, then glitter drifting down.</summary>
        BlastFireworks,
        /// <summary>The default cartoon cloud burst, its clouds and shock ring painted in the plane's team colour when played.</summary>
        BlastTeam,

        // Phase 11 VFX pass. Appended for the same reason.
        /// <summary>
        /// A plane punching into or out of a cloud: white wisps torn off round it and flung back along its path
        /// (<see cref="Flight.PlaneVapour"/>). A one-shot.
        /// </summary>
        CloudPunch,
        /// <summary>
        /// Thin white streaks rushing past the edges of the view at boost and top speed, on the camera only
        /// (<see cref="CameraSystem.SpeedLines"/>). A looping emitter, simulated in the camera's own space.
        /// </summary>
        SpeedLines,

        // More cosmetic shoot-down blasts (ExplosionCatalog), appended for the same reason.
        /// <summary>The old fiery shoot-down: flash, fireball, black smoke, debris, sparks, shock ring and a "BOOM!".</summary>
        BlastFireball,
        /// <summary>A comic-book hit: hot-coloured inked clouds, white action lines flung out and a "KAPOW!" on a double burst.</summary>
        BlastKapow,
        /// <summary>A blue-white crackle: lightning bolts thrown out every way, sparks, pale clouds and a "ZAP!".</summary>
        BlastZap,
        /// <summary>A burst pillow: a white cloud and a flurry of feathers tumbling slowly down, and a "FWUMP!".</summary>
        BlastFeathers,
    }

    public static class VfxKinds
    {
        /// <summary>Whether <paramref name="kind"/> is a looping emitter (attached, then stopped) rather than a one-shot.</summary>
        public static bool IsLoop(VfxKind kind) =>
            kind >= VfxKind.DamageSmokeLight && kind <= VfxKind.BoatWake || kind == VfxKind.SpeedLines;
    }
}
