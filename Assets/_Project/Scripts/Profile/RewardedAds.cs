using System;
using UnityEngine;

namespace WingingIt.Profile
{
    public enum AdResult
    {
        /// <summary>Watched to the end: the network says the reward is earned.</summary>
        Rewarded,
        /// <summary>Closed before the end: no reward, the offer stays.</summary>
        Skipped,
        /// <summary>The network couldn't show one (no fill, no connection).</summary>
        Failed,
    }

    /// <summary>
    /// One ad network's rewarded video (Design/01-Game-Design/economy-and-monetization.md#stores-by-platform-decided-2026-11-18):
    /// LevelPlay on iOS / Android, none on PC (the free gift timer is the PC's free coins), <see cref="FakeAdBackend"/> in
    /// the Editor. Once LevelPlay is in, a backend reports <see cref="AdResult.Rewarded"/> only after the network's
    /// server-to-server reward callback has reached our server.
    /// </summary>
    public interface IAdBackend
    {
        /// <summary>An ad is loaded and can be shown now.</summary>
        bool Ready { get; }
        /// <summary>Shows a rewarded ad for <paramref name="placement"/>; <paramref name="done"/> hears how it ended, once.</summary>
        void ShowRewarded(string placement, Action<AdResult> done);
    }

    /// <summary>Which ad network this platform has, if any.</summary>
    public static class RewardedAds
    {
        /// <summary>The placement name set up in the ad network's console for the post-match double.</summary>
        public const string DoubleCoinsPlacement = "double_coins";

        static IAdBackend s_backend;
        static bool s_backendChosen;

        /// <summary>
        /// This platform's rewarded ads, or null where there are none (PC, and everywhere until LevelPlay is in). The
        /// <see cref="FakeAdBackend"/> stands in for the Editor and mobile development builds; <c>-noAds</c> turns it off.
        /// </summary>
        public static IAdBackend Backend
        {
            get
            {
                if (!s_backendChosen)
                {
                    s_backendChosen = true;
                    bool fake = Application.isEditor || (Debug.isDebugBuild && Application.isMobilePlatform);
                    if (fake && Array.IndexOf(Environment.GetCommandLineArgs(), "-noAds") < 0)
                        s_backend = new FakeAdBackend();
                }
                return s_backend;
            }
            set
            {
                s_backend = value;
                s_backendChosen = true;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_backend = null;
            s_backendChosen = false;
        }
    }

    /// <summary>
    /// The scoreboard's WATCH AD · DOUBLE offer for one match payout (decided provisionally 2026-11-26): a rewarded ad
    /// pays the match's coins (match + score + win) once more. Level-up coins aren't doubled. One double per payout; a
    /// skipped or failed ad leaves the offer open. Online, the offer lasts past the scoreboard into the next warmup and
    /// <see cref="Expire"/>s when that round's play starts. Pure apart from the backend it's given, so it's
    /// EditMode-testable.
    /// </summary>
    public sealed class DoubleCoinsOffer
    {
        public enum State { Open, Showing, Doubled, Expired }

        public readonly CoinPayout Payout;
        public State Current { get; private set; } = State.Open;
        /// <summary>How the last ad ended, or null before the first.</summary>
        public AdResult? LastResult { get; private set; }
        bool _expireAfterAd;

        public DoubleCoinsOffer(CoinPayout payout) => Payout = payout;

        /// <summary>The coins the ad adds.</summary>
        public int Bonus => Payout.Total;

        /// <summary>The coins this match paid in all: the payout, and the bonus once the ad has paid it.</summary>
        public int Total => Current == State.Doubled ? (int)Math.Min((long)Payout.Total + Bonus, int.MaxValue) : Payout.Total;

        /// <summary>The button should show: there's something to double, an ad network here, and it's not paid yet.</summary>
        public bool Offered(IAdBackend backend) =>
            backend != null && Bonus > 0 && Current is State.Open or State.Showing;

        /// <summary>The button can be pressed now: offered, an ad is loaded, and none is playing.</summary>
        public bool CanWatch(IAdBackend backend) => Offered(backend) && Current == State.Open && backend.Ready;

        /// <summary>
        /// Shows the ad; when it reports <see cref="AdResult.Rewarded"/> the bonus goes into <paramref name="profile"/>.
        /// Returns false (and does nothing) if <see cref="CanWatch"/> says no. A backend that answers twice pays once.
        /// </summary>
        public bool Watch(PlayerProfile profile, IAdBackend backend)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (!CanWatch(backend))
                return false;
            Current = State.Showing;
            backend.ShowRewarded(RewardedAds.DoubleCoinsPlacement, result =>
            {
                if (Current != State.Showing)
                    return;
                LastResult = result;
                if (result == AdResult.Rewarded)
                {
                    profile.AddCoins(Bonus);
                    Current = State.Doubled;
                    Debug.Log($"[Ads] double coins: +{Bonus} coins, {profile.Coins} now");
                }
                else
                {
                    Current = _expireAfterAd ? State.Expired : State.Open;
                    Debug.Log($"[Ads] double coins: ad {result}, nothing paid");
                }
            });
            return true;
        }

        /// <summary>
        /// The time to take the offer is over (online: the next round's play started). An open offer goes; an ad still
        /// playing is let finish, and pays if it's watched to the end, since the player sat through it.
        /// </summary>
        public void Expire()
        {
            if (Current == State.Open)
                Current = State.Expired;
            else if (Current == State.Showing)
                _expireAfterAd = true;
        }

        /// <summary>The button's text: WATCH AD · +N, TRY AGAIN · +N after a skipped or failed ad, LOADING AD while none is ready, AD PLAYING while one is on.</summary>
        public string ButtonLabel(IAdBackend backend)
        {
            if (Current == State.Showing)
                return "AD PLAYING";
            if (!CanWatch(backend))
                return "LOADING AD";
            return LastResult is AdResult.Failed or AdResult.Skipped
                ? $"TRY AGAIN · +{Bonus:#,0}"
                : $"WATCH AD · +{Bonus:#,0}";
        }
    }

    /// <summary>
    /// The Editor's ad network: every ad ends at once with <see cref="NextResult"/> (Rewarded unless a test says
    /// otherwise), so the double can be played without LevelPlay. With <see cref="Hold"/> set, ads wait until
    /// <see cref="Finish"/> (tests of an ad still playing). Never used in a release build.
    /// </summary>
    public sealed class FakeAdBackend : IAdBackend
    {
        public bool Ready { get; set; } = true;
        public AdResult NextResult = AdResult.Rewarded;
        public bool Hold;
        Action<AdResult> _waiting;

        public void ShowRewarded(string placement, Action<AdResult> done)
        {
            Debug.Log($"[Ads] fake rewarded ad ({placement})");
            if (Hold)
            {
                _waiting = done;
                return;
            }
            var result = NextResult;
            NextResult = AdResult.Rewarded;
            done?.Invoke(result);
        }

        /// <summary>Ends a held ad with <paramref name="result"/>.</summary>
        public void Finish(AdResult result)
        {
            var done = _waiting;
            _waiting = null;
            done?.Invoke(result);
        }
    }
}
