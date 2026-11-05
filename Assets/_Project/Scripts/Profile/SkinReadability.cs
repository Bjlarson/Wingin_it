using UnityEngine;

namespace WingingIt.Profile
{
    /// <summary>
    /// The readability rule for skin colours (art-direction.md, readability rules): a skin may not paint so much of a plane
    /// in a strong colour close to a team colour that the plane passes for that team at a distance. Checked against the
    /// normal team pair; the high-contrast pair is covered by hiding other pilots' skins
    /// (<see cref="WingingIt.Settings.GameSettings.ShowOtherSkins"/>). Pure, so the skin textures are tested against it.
    /// </summary>
    public static class SkinReadability
    {
        /// <summary>The normal team pair the rule is held against (team 0 blue, team 1 red, as the match colours them).</summary>
        public static readonly Color[] TeamColors = { new(0.35f, 0.6f, 1f), new(1f, 0.38f, 0.32f) };

        /// <summary>The largest share of a skin's painted texels that may look like one team colour.</summary>
        public const float MaxTeamLikeShare = 0.15f;
        /// <summary>Hue (degrees) within which a strong colour looks like a team colour.</summary>
        public const float HueWindow = 20f;
        /// <summary>Below this saturation or value a colour is a grey, white or dark, never a team colour.</summary>
        public const float MinSaturation = 0.4f, MinValue = 0.3f;

        /// <summary>Whether <paramref name="color"/> is strong and within <see cref="HueWindow"/> of <paramref name="team"/>'s hue.</summary>
        public static bool LooksLike(Color color, Color team)
        {
            Color.RGBToHSV(color, out float h, out float s, out float v);
            if (s < MinSaturation || v < MinValue)
                return false;
            Color.RGBToHSV(team, out float th, out _, out _);
            float d = Mathf.Abs(h - th) * 360f;
            return Mathf.Min(d, 360f - d) <= HueWindow;
        }

        /// <summary>The share (0..1) of painted texels (alpha over half) of <paramref name="pixels"/> that look like <paramref name="team"/>.</summary>
        public static float TeamLikeShare(Color32[] pixels, Color team)
        {
            int painted = 0, like = 0;
            foreach (var p in pixels)
            {
                if (p.a < 128)
                    continue;
                painted++;
                if (LooksLike(p, team))
                    like++;
            }
            return painted == 0 ? 0f : like / (float)painted;
        }

        /// <summary>The largest <see cref="TeamLikeShare"/> over the normal team pair, and the team it's for.</summary>
        public static float WorstShare(Color32[] pixels, out int team)
        {
            team = -1;
            float worst = 0f;
            for (int i = 0; i < TeamColors.Length; i++)
            {
                float share = TeamLikeShare(pixels, TeamColors[i]);
                if (share > worst)
                {
                    worst = share;
                    team = i;
                }
            }
            return worst;
        }
    }
}
