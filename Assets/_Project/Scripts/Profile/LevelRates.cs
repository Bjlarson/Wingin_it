using System;
using UnityEngine;

namespace WingingIt.Profile
{
    /// <summary>
    /// What one match gave in XP and why (finishing, the pilot's personal score, the win bonus), and the levels and
    /// level-up coins it brought (see Design/01-Game-Design/progression.md#player-level).
    /// </summary>
    public readonly struct XpAward
    {
        public readonly int Base;
        public readonly int Score;
        public readonly int Win;
        /// <summary>The player's level before and after the award.</summary>
        public readonly int LevelBefore, LevelAfter;
        /// <summary>Coins paid for the levels gained.</summary>
        public readonly int LevelCoins;

        public XpAward(int @base, int score, int win, int levelBefore, int levelAfter, int levelCoins)
        {
            Base = @base;
            Score = score;
            Win = win;
            LevelBefore = levelBefore;
            LevelAfter = levelAfter;
            LevelCoins = levelCoins;
        }

        public int Total => (int)Math.Min((long)Base + Score + Win, int.MaxValue);
        public int LevelsGained => LevelAfter - LevelBefore;

        /// <summary>"+230 XP · LEVEL 7", or "+230 XP · LEVEL UP 8 (+100 COINS)", for the online panel.</summary>
        public string Breakdown => LevelsGained > 0
            ? $"+{Total} XP · LEVEL UP {LevelAfter} (+{LevelCoins} COINS)"
            : $"+{Total} XP · LEVEL {LevelAfter}";

        public override string ToString() =>
            $"{Total} xp ({Base} match + {Score} score + {Win} win), level {LevelBefore}" +
            (LevelsGained > 0 ? $" -> {LevelAfter} (+{LevelCoins} coins)" : "");
    }

    /// <summary>
    /// Player XP and the level curve (Phase 9, decided 2026-11-04): a finished match gives <c>base + score (+ win
    /// bonus)</c> XP, the personal score counted point for point (so kills, assists and objectives all count). Going
    /// from level n to n+1 costs <c>firstLevel + perLevel · (n − 1)</c> XP, with no cap, and each level-up pays coins.
    /// Kept in Resources/<see cref="ResourcePath"/> so they tune without code.
    /// </summary>
    [CreateAssetMenu(menuName = "Winging It/Level Rates", fileName = "LevelRates")]
    public class LevelRates : ScriptableObject
    {
        public const string ResourcePath = "LevelRates";

        [Tooltip("XP for every finished match, win or lose, so losing still levels.")]
        [SerializeField, Min(0)] int matchXp = 100;
        [Tooltip("XP per personal score point (kill 50 = 50 XP at 1).")]
        [SerializeField, Min(0)] int xpPerPoint = 1;
        [Tooltip("Extra XP when the pilot's side wins. None for a draw.")]
        [SerializeField, Min(0)] int winXp = 100;
        [Tooltip("XP from level 1 to level 2.")]
        [SerializeField, Min(1)] int firstLevel = 600;
        [Tooltip("How much more each level after that costs than the one before.")]
        [SerializeField, Min(0)] int perLevel = 100;
        [Tooltip("Coins paid for every level gained.")]
        [SerializeField, Min(0)] int levelUpCoins = 100;

        static LevelRates s_current;
        static bool s_searched;

        public int MatchXp => matchXp;
        public int XpPerPoint => xpPerPoint;
        public int WinXp => winXp;
        public int LevelUpCoins => levelUpCoins;

        /// <summary>The rates from Resources/<see cref="ResourcePath"/> unless set (tests can swap them); never null.</summary>
        public static LevelRates Current
        {
            get
            {
                if (!s_searched)
                {
                    s_searched = true;
                    s_current = Resources.Load<LevelRates>(ResourcePath);
                    if (s_current == null)
                    {
                        Debug.LogWarning($"[Level] No Resources/{ResourcePath} asset: using the default rates");
                        s_current = CreateInstance<LevelRates>();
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
        public static LevelRates Create(int matchXp, int xpPerPoint, int winXp, int firstLevel, int perLevel, int levelUpCoins)
        {
            var rates = CreateInstance<LevelRates>();
            rates.matchXp = Mathf.Max(0, matchXp);
            rates.xpPerPoint = Mathf.Max(0, xpPerPoint);
            rates.winXp = Mathf.Max(0, winXp);
            rates.firstLevel = Mathf.Max(1, firstLevel);
            rates.perLevel = Mathf.Max(0, perLevel);
            rates.levelUpCoins = Mathf.Max(0, levelUpCoins);
            return rates;
        }

        /// <summary>XP to go from <paramref name="level"/> to the next one (level 1 and up).</summary>
        public long XpToNext(int level) => Mathf.Max(1, firstLevel) + (long)Mathf.Max(0, perLevel) * (Math.Max(1, level) - 1);

        /// <summary>Total XP that reaches <paramref name="level"/> (0 for level 1).</summary>
        public long XpForLevel(int level)
        {
            long n = Math.Max(1, level) - 1; // levels climbed
            return n * Mathf.Max(1, firstLevel) + (long)Mathf.Max(0, perLevel) * n * (n - 1) / 2;
        }

        /// <summary>The level a player with <paramref name="xp"/> total XP is at (1 and up).</summary>
        public int LevelAt(long xp)
        {
            if (xp <= 0)
                return 1;
            // solve XpForLevel(L) <= xp from a float guess, then fix it up by stepping
            double a = Mathf.Max(0, perLevel) / 2.0, b = Mathf.Max(1, firstLevel) - a;
            double n = a > 0 ? (-b + Math.Sqrt(b * b + 4 * a * xp)) / (2 * a) : xp / (double)b;
            int level = (int)Math.Max(1, Math.Min(int.MaxValue - 1, Math.Floor(n) + 1));
            while (level > 1 && XpForLevel(level) > xp)
                level--;
            while (level < int.MaxValue - 1 && XpForLevel(level + 1) <= xp)
                level++;
            return level;
        }

        /// <summary>How far through the current level <paramref name="xp"/> is: XP into it, and the level's full cost.</summary>
        public (long into, long of) Progress(long xp)
        {
            int level = LevelAt(xp);
            return (Math.Max(0, xp) - XpForLevel(level), XpToNext(level));
        }

        /// <summary>The XP a pilot with <paramref name="points"/> personal score earns (negative points count as none).</summary>
        public (int @base, int score, int win) Earned(int points, bool won)
        {
            long score = (long)Mathf.Max(0, points) * xpPerPoint;
            return (matchXp, (int)Math.Min(score, int.MaxValue), won ? winXp : 0);
        }

        /// <summary>Gives a finished match's XP to <paramref name="profile"/>, with the coins for any levels gained, and logs it.</summary>
        public XpAward Award(PlayerProfile profile, int points, bool won)
        {
            var (b, s, w) = Earned(points, won);
            return Grant(profile, b, s, w);
        }

        /// <summary>Gives an already-settled XP award (the server's, online) to <paramref name="profile"/>, with the coins for any levels gained.</summary>
        public XpAward Grant(PlayerProfile profile, int b, int s, int w)
        {
            long total = Math.Min((long)b + s + w, int.MaxValue);
            int before = LevelAt(profile.Xp);
            int after = LevelAt(Math.Min((long)profile.Xp + total, int.MaxValue));
            int coins = (int)Math.Min((long)(after - before) * levelUpCoins, int.MaxValue);
            profile.AddXp((int)total, coins);
            var award = new XpAward(b, s, w, before, after, coins);
            Debug.Log($"[Level] match gave {award}: {profile.Xp} xp now");
            return award;
        }
    }
}
