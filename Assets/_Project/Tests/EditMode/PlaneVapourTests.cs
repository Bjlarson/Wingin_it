using NUnit.Framework;
using WingingIt.CameraSystem;
using WingingIt.Effects;
using WingingIt.Flight;

namespace WingingIt.Tests
{
    /// <summary>Phase 11 VFX pass: when wingtip vapour, cloud punches and speed lines show, and how strongly.</summary>
    public class PlaneVapourTests
    {
        [Test]
        public void PullG_IsTurnRateTimesSpeed_EitherWay()
        {
            Assert.AreEqual(1f, PlaneVapour.PullG(0f, 100f), 1e-5f, "level flight is 1 g");
            Assert.AreEqual(1f, PlaneVapour.PullG(85f, 0f), 1e-5f, "no speed, no pull");
            float g = PlaneVapour.PullG(85f, 110f); // a Fighter's full pull at top speed
            Assert.AreEqual(1f + 85f * UnityEngine.Mathf.Deg2Rad * 110f / 9.81f, g, 1e-3f);
            Assert.AreEqual(g, PlaneVapour.PullG(-85f, 110f), 1e-5f, "pushing over pulls as hard");
        }

        [Test]
        public void Vapour_StartsInAHardPull_AndIsFullInABarrelRoll()
        {
            Assert.AreEqual(0f, PlaneVapour.StrengthAt(PlaneVapour.StartG, false, true), "nothing up to the start");
            Assert.AreEqual(0f, PlaneVapour.StrengthAt(3f, false, true), "a gentle turn shows nothing");
            Assert.AreEqual(0.5f, PlaneVapour.StrengthAt((PlaneVapour.StartG + PlaneVapour.FullG) / 2f, false, true), 1e-5f);
            Assert.AreEqual(1f, PlaneVapour.StrengthAt(20f, false, true), "full from FullG up");
            Assert.AreEqual(1f, PlaneVapour.StrengthAt(1f, true, true), "a barrel roll streams it, pull or not");
            Assert.AreEqual(0f, PlaneVapour.StrengthAt(20f, true, false), "never on the ground");
            // A Fighter pulling hard at cruise speed shows some; half stick at cruise shows none.
            Assert.Greater(PlaneVapour.StrengthAt(PlaneVapour.PullG(85f, 80f), false, true), 0f);
            Assert.AreEqual(0f, PlaneVapour.StrengthAt(PlaneVapour.PullG(30f, 80f), false, true));
        }

        [Test]
        public void Vapour_FainterInALighterPull_FadingDownTheRibbon()
        {
            var light = PlaneVapour.Colors(0f).alphaKeys;
            var full = PlaneVapour.Colors(1f).alphaKeys;
            Assert.Less(light[0].alpha, full[0].alpha);
            Assert.AreEqual(PlaneVapour.MaxAlpha, full[0].alpha, 1e-5f);
            Assert.AreEqual(0f, full[full.Length - 1].alpha, "gone by the end of the ribbon");
        }

        [Test]
        public void CloudPunch_OnlyCrossingTheEdge_AtSpeed_InTheAir()
        {
            Assert.IsTrue(PlaneVapour.Punches(false, true, 80f, true), "going in");
            Assert.IsTrue(PlaneVapour.Punches(true, false, 80f, true), "coming out");
            Assert.IsFalse(PlaneVapour.Punches(true, true, 80f, true), "staying in");
            Assert.IsFalse(PlaneVapour.Punches(false, false, 80f, true), "staying out");
            Assert.IsFalse(PlaneVapour.Punches(false, true, PlaneVapour.PunchSpeed - 1f, true), "drifting in");
            Assert.IsFalse(PlaneVapour.Punches(false, true, 80f, false), "not on the ground");
        }

        [Test]
        public void SpeedLines_AtBoost_OrDivingPastTopSpeed()
        {
            Assert.AreEqual(0f, SpeedLines.TargetStrength(0.9f, false, true, true), "cruising: none");
            Assert.AreEqual(0f, SpeedLines.TargetStrength(SpeedLines.StartSpeed, false, true, true), "at top speed: none yet");
            Assert.AreEqual(1f, SpeedLines.TargetStrength(0.5f, true, true, true), "boosting: full");
            Assert.AreEqual(0.5f, SpeedLines.TargetStrength((SpeedLines.StartSpeed + SpeedLines.FullSpeed) / 2f, false, true, true), 1e-5f);
            Assert.AreEqual(1f, SpeedLines.TargetStrength(2f, false, true, true));
            Assert.AreEqual(0f, SpeedLines.TargetStrength(2f, true, false, true), "not on the ground");
            Assert.AreEqual(0f, SpeedLines.TargetStrength(2f, true, true, false), "the SPEED LINES setting turns them off");
        }

        [Test]
        public void NewKinds_CloudPunchIsAOneShot_SpeedLinesLoop()
        {
            Assert.IsFalse(VfxKinds.IsLoop(VfxKind.CloudPunch));
            Assert.IsTrue(VfxKinds.IsLoop(VfxKind.SpeedLines));
            Assert.IsFalse(VfxKinds.IsLoop(VfxKind.BlastTeam), "the cosmetic blasts before them stay one-shots");
        }
    }
}
