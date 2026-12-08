namespace SS3D.Systems.Rounds
{
    /// <summary>Warnings before a timed round ends (<c>sandbox-server.md</c> §3).</summary>
    public static class RoundEndWarnings
    {
        /// <summary>The warning for this many seconds left, or null when none is due.</summary>
        public static string For(int secondsLeft) => secondsLeft switch
        {
            300 => "The round ends in 5 minutes.",
            60 => "The round ends in 1 minute.",
            _ => null,
        };
    }
}
