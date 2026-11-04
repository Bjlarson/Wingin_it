using NUnit.Framework;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    /// <summary>
    /// Every PlayMode test plays on a profile in memory, so matches that end in a test pay their coins there, not into
    /// the player's real save. Tests that read the payout make their own.
    /// </summary>
    [SetUpFixture]
    public class TestProfile
    {
        [OneTimeSetUp]
        public void UseMemoryProfile() => PlayerProfile.UseForTests(new PlayerProfile(null));

        [OneTimeTearDown]
        public void Restore() => PlayerProfile.UseForTests(null);
    }
}
