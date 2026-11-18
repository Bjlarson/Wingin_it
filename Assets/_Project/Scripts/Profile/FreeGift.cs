using System;

namespace WingingIt.Profile
{
    /// <summary>
    /// The free gift timer (decided 2026-11-17, Design/01-Game-Design/economy-and-monetization.md#free-gift-timer):
    /// <see cref="Coins"/> free coins every <see cref="IntervalHours"/> hours, claimed on the PRIZES screen. Gifts don't
    /// pile up: the timer starts when one is claimed, so a player who's away a week still gets one. A clock set back
    /// can't skip the wait: a claim time in the future counts as just claimed. Pure, so it's EditMode-testable.
    /// </summary>
    public static class FreeGift
    {
        public const int Coins = 75;
        public const double IntervalHours = 4;
        public static readonly TimeSpan Interval = TimeSpan.FromHours(IntervalHours);

        /// <summary>How long until the next gift is ready (zero when it is). Never longer than <see cref="Interval"/>.</summary>
        public static TimeSpan Remaining(long lastClaimUtcTicks, DateTime utcNow)
        {
            if (lastClaimUtcTicks <= 0)
                return TimeSpan.Zero;
            var since = utcNow - new DateTime(Math.Min(lastClaimUtcTicks, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
            if (since < TimeSpan.Zero)
                since = TimeSpan.Zero; // the clock went back
            return since >= Interval ? TimeSpan.Zero : Interval - since;
        }

        public static bool IsReady(long lastClaimUtcTicks, DateTime utcNow) => Remaining(lastClaimUtcTicks, utcNow) == TimeSpan.Zero;

        /// <summary>"READY", or "2H 05M" / "14M" until the next gift.</summary>
        public static string Countdown(TimeSpan remaining)
        {
            if (remaining <= TimeSpan.Zero)
                return "READY";
            int mins = (int)Math.Ceiling(remaining.TotalMinutes);
            return mins >= 60 ? $"{mins / 60}H {mins % 60:00}M" : $"{mins}M";
        }

        /// <summary>Pays the gift if it's ready: false, nothing changes, if not.</summary>
        public static bool TryClaim(PlayerProfile profile, DateTime utcNow)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            return profile.TryClaimGift(utcNow, Coins);
        }
    }
}
