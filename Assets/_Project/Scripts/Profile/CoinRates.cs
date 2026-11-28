using System;
using UnityEngine;

namespace WingingIt.Profile
{
    /// <summary>
    /// What one match paid and why: the base every finished match earns, the share of the pilot's personal score, and
    /// the win bonus (see Design/01-Game-Design/economy-and-monetization.md#earning).
    /// </summary>
    public readonly struct CoinPayout
    {
        public readonly int Base;
        public readonly int Score;
        public readonly int Win;

        public CoinPayout(int @base, int score, int win)
        {
            Base = @base;
            Score = score;
            Win = win;
        }

        public int Total => (int)Math.Min((long)Base + Score + Win, int.MaxValue);

        /// <summary>"+130 COINS · MATCH 50 · SCORE 30 · WIN 50", for screens with one line to spare (the online panel).</summary>
        public string Breakdown => $"+{Total} COINS · MATCH {Base} · SCORE {Score} · WIN {Win}";

        /// <summary>"130 coins (50 match + 30 score + 50 win)", for the logs.</summary>
        public override string ToString() => $"{Total} coins ({Base} match + {Score} score + {Win} win)";
    }

    /// <summary>
    /// The match payout rates (Phase 9a): <c>coins = base + floor(score / pointsPerCoin) (+ win bonus)</c>, paid to a
    /// pilot who sees the match end. Kept in Resources/<see cref="ResourcePath"/> so they tune without code. Decided
    /// 2026-11-04 (Design/01-Game-Design/economy-and-monetization.md): the cheapest skin in about 2 matches, the dearest in about 20.
    /// </summary>
    [CreateAssetMenu(menuName = "Winging It/Coin Rates", fileName = "CoinRates")]
    public class CoinRates : ScriptableObject
    {
        public const string ResourcePath = "CoinRates";

        [Tooltip("Coins for every finished match, win or lose, so losing still progresses.")]
        [SerializeField, Min(0)] int matchBase = 50;
        [Tooltip("Personal score points per coin (kill 50 = 5 coins at 10).")]
        [SerializeField, Min(1)] int pointsPerCoin = 10;
        [Tooltip("Extra coins when the pilot's side wins. None for a draw.")]
        [SerializeField, Min(0)] int winBonus = 50;

        static CoinRates s_current;
        static bool s_searched;

        public int MatchBase => matchBase;
        public int PointsPerCoin => pointsPerCoin;
        public int WinBonus => winBonus;

        /// <summary>The rates from Resources/<see cref="ResourcePath"/> unless set (tests can swap them); never null.</summary>
        public static CoinRates Current
        {
            get
            {
                if (!s_searched)
                {
                    s_searched = true;
                    s_current = Resources.Load<CoinRates>(ResourcePath);
                    if (s_current == null)
                    {
                        Debug.LogWarning($"[Coins] No Resources/{ResourcePath} asset: paying the default rates");
                        s_current = CreateInstance<CoinRates>();
                    }
                }
                return s_current;
            }
            set
            {
                s_current = value;
                s_searched = value != null;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_current = null;
            s_searched = false;
        }

        /// <summary>For tests: rates not saved as an asset.</summary>
        public static CoinRates Create(int matchBase, int pointsPerCoin, int winBonus)
        {
            var rates = CreateInstance<CoinRates>();
            rates.matchBase = Mathf.Max(0, matchBase);
            rates.pointsPerCoin = Mathf.Max(1, pointsPerCoin);
            rates.winBonus = Mathf.Max(0, winBonus);
            return rates;
        }

        /// <summary>What a pilot with <paramref name="points"/> personal score earns (negative points count as none).</summary>
        public CoinPayout Payout(int points, bool won) =>
            new(matchBase, Mathf.Max(0, points) / Mathf.Max(1, pointsPerCoin), won ? winBonus : 0);

        /// <summary>Pays a finished match into <paramref name="profile"/> and logs it. Returns what was paid.</summary>
        public CoinPayout Pay(PlayerProfile profile, int points, bool won)
        {
            var payout = Payout(points, won);
            Grant(profile, payout);
            Debug.Log($"[Coins] match paid {payout} for {points} points{(won ? ", a win" : "")}: {profile.Coins} coins now");
            return payout;
        }

        /// <summary>Pays an already-settled <paramref name="payout"/> (the server's, online) into <paramref name="profile"/>.</summary>
        public static void Grant(PlayerProfile profile, CoinPayout payout) => profile.AddCoins(payout.Total);
    }
}
