using System;

namespace SS3D.Systems.Settings
{
    /// <summary>
    /// First-run display defaults for a Steam Deck: a 7" 1280×800 screen on a handheld GPU. Applied only when no settings
    /// file exists, so a player's own choices always win. Steam sets <c>SteamDeck=1</c> on the Deck, in Game Mode and on
    /// the desktop alike.
    /// </summary>
    public static class HandheldDefaults
    {
        public const string SteamDeckVariable = "SteamDeck";

        /// <summary>Offsets the HUD's 800p screen scale (about 0.8) so text stays readable at arm's length.</summary>
        public const float SteamDeckUiScale = 1.25f;

        public static bool IsSteamDeck(Func<string, string> environment) =>
            environment?.Invoke(SteamDeckVariable) == "1";

        public static bool IsSteamDeck() => IsSteamDeck(Environment.GetEnvironmentVariable);

        public static void ApplySteamDeck(PlayerDisplaySettings display)
        {
            display.WindowMode = PlayerWindowMode.Borderless;
            display.Quality = PlayerQualityTier.Low;
            display.RenderScale = 0.77f;
            display.Upscaler = PlayerUpscaler.Fsr1;
            display.AntiAliasing = PlayerAntiAliasing.Fxaa;
            display.VSync = true;
            display.FrameCap = 30;
            display.UiScale = SteamDeckUiScale;
        }
    }
}
