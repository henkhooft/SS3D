using NUnit.Framework;
using SS3D.Systems.Settings;

namespace EditorTests
{
    public class HandheldDefaultsTests
    {
        [TestCase("1", true)]
        [TestCase("0", false)]
        [TestCase(null, false)]
        public void SteamDeckIsDetectedFromSteamsVariable(string value, bool expected)
        {
            Assert.AreEqual(expected, HandheldDefaults.IsSteamDeck(name => name == HandheldDefaults.SteamDeckVariable ? value : null));
        }

        [Test]
        public void SteamDeckDefaultsSurviveSanitizing()
        {
            PlayerSettings settings = new();
            HandheldDefaults.ApplySteamDeck(settings.Display);
            PlayerDisplaySettings expected = new();
            HandheldDefaults.ApplySteamDeck(expected);

            settings.Sanitize();

            Assert.AreEqual(expected.Quality, settings.Display.Quality);
            Assert.AreEqual(expected.RenderScale, settings.Display.RenderScale);
            Assert.AreEqual(expected.FrameCap, settings.Display.FrameCap);
            Assert.AreEqual(expected.UiScale, settings.Display.UiScale);
            Assert.AreEqual(PlayerQualityTier.Low, settings.Display.Quality);
        }
    }
}
