using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using WingingIt.Profile;
using WingingIt.Settings;

namespace WingingIt.Tests
{
    /// <summary>The readability rules for cosmetics (art-direction.md): skins never pass for a team, and the Other skins setting.</summary>
    public class SkinReadabilityTests
    {
        static Color32[] Fill(int n, Color color, int m = 0, Color other = default) =>
            Enumerable.Repeat((Color32)color, n).Concat(Enumerable.Repeat((Color32)other, m)).ToArray();

        [Test]
        public void LooksLike_StrongColoursNearATeamHue_Only()
        {
            Color red = SkinReadability.TeamColors[1], blue = SkinReadability.TeamColors[0];
            Assert.IsTrue(SkinReadability.LooksLike(new Color(0.94f, 0.3f, 0.3f), red), "a red");
            Assert.IsTrue(SkinReadability.LooksLike(new Color(0.9f, 0.15f, 0.25f), red), "a crimson, across hue 0");
            Assert.IsTrue(SkinReadability.LooksLike(new Color(0.1f, 0.3f, 0.8f), blue), "a navy");
            Assert.IsFalse(SkinReadability.LooksLike(new Color(1f, 0.82f, 0.12f), red), "safety yellow");
            Assert.IsFalse(SkinReadability.LooksLike(new Color(0.95f, 0.33f, 0.6f), red), "a pink");
            Assert.IsFalse(SkinReadability.LooksLike(new Color(0.6f, 0.5f, 0.5f), red), "a greyish pink");
            Assert.IsFalse(SkinReadability.LooksLike(new Color(0.2f, 0.05f, 0.05f), red), "near black");
        }

        [Test]
        public void TeamLikeShare_CountsPaintedTexelsOnly()
        {
            var red = new Color(1f, 0.35f, 0.3f);
            var px = Fill(30, red, 70, new Color(1f, 0.85f, 0.1f));
            Assert.AreEqual(0.3f, SkinReadability.TeamLikeShare(px, SkinReadability.TeamColors[1]), 1e-4f);
            var clear = Fill(30, red).Concat(Enumerable.Repeat(new Color32(255, 80, 70, 0), 500)).ToArray();
            Assert.AreEqual(1f, SkinReadability.TeamLikeShare(clear, SkinReadability.TeamColors[1]), 1e-4f, "clear texels are the palette");
            Assert.AreEqual(1f, SkinReadability.WorstShare(px.Take(30).ToArray(), out int team), 1e-4f);
            Assert.AreEqual(1, team);
        }

        [Test]
        public void NoShippedSkin_PassesForATeam()
        {
            var shipped = Resources.Load<SkinCatalog>(SkinCatalog.ResourcePath);
            int checkedTextures = 0;
            foreach (var skin in shipped.Skins)
            foreach (var t in skin.textures ?? new SkinCatalog.ClassTexture[0])
            {
                if (t.texture == null)
                    continue;
                // The imported textures aren't readable: read the PNG the skin build wrote.
                var png = new Texture2D(2, 2);
                try
                {
                    Assert.IsTrue(png.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(t.texture))), t.texture.name);
                    float share = SkinReadability.WorstShare(png.GetPixels32(), out int team);
                    Assert.LessOrEqual(share, SkinReadability.MaxTeamLikeShare,
                        $"'{skin.id}' on {t.stats.displayName}: {share:P0} of it looks like team {team}'s colour " +
                        "(change its colours in ArtSource/Skins/build_skins.py)");
                    checkedTextures++;
                }
                finally
                {
                    Object.DestroyImmediate(png);
                }
            }
            Assert.Greater(checkedTextures, 40, "every theme's four class textures");
        }

        [Test]
        public void OtherSkins_AutoHidesThemWithHighContrastTeamColours()
        {
            var d = new SettingsData();
            Assert.AreEqual(OtherSkinsMode.Auto, d.otherSkins, "the default");
            Assert.IsTrue(GameSettings.ShowsOtherSkins(d));
            d.teamColors = TeamColorMode.HighContrast;
            Assert.IsFalse(GameSettings.ShowsOtherSkins(d), "gold and orange skins would pass for the orange team");
            d.otherSkins = OtherSkinsMode.Show;
            Assert.IsTrue(GameSettings.ShowsOtherSkins(d));
            d.teamColors = TeamColorMode.Default;
            d.otherSkins = OtherSkinsMode.Hide;
            Assert.IsFalse(GameSettings.ShowsOtherSkins(d));
        }

        sealed class MemoryStore : ISettingsStore
        {
            public string Json;
            public string Load() => Json;
            public void Save(string json) => Json = json;
        }

        [Test]
        public void HiddenSkins_DrawOtherPilotsInTheFactoryFinish_ButNeverTheOwnPlane()
        {
            var settings = new GameSettings(false, new MemoryStore());
            GameSettings.UseForTests(settings);
            var go = new GameObject("plane");
            try
            {
                var visuals = go.AddComponent<WingingIt.Flight.PlaneVisuals>();
                visuals.SkinId = "gilded";
                Assert.AreEqual("gilded", visuals.DrawnSkinId);
                settings.Set(s => s.otherSkins = OtherSkinsMode.Hide);
                Assert.AreEqual(PlayerProfile.DefaultSkinId, visuals.DrawnSkinId, "another pilot's plane");
                visuals.IsOwnPlane = true;
                Assert.AreEqual("gilded", visuals.DrawnSkinId, "the player's own plane always wears its skin");
            }
            finally
            {
                Object.DestroyImmediate(go);
                GameSettings.UseForTests(null);
            }
        }
    }
}
