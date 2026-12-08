namespace SS3D.Systems.Entities
{
    public static class RespawnRules
    {
        /// <summary>Why a respawn is refused, or null when it is allowed.</summary>
        public static string Refusal(bool enabled, bool roundOngoing, bool isGhost, int secondsLeft, bool isObserver = false)
        {
            // Observers chose to watch, not play (observer.md §2): never a body this round.
            if (isObserver) return "Observers can't respawn.";
            if (!enabled) return "Respawn is off on this server.";
            if (!roundOngoing) return "You can only respawn during a round.";
            if (!isGhost) return "Only ghosts can respawn.";
            return secondsLeft > 0 ? $"You can respawn in {secondsLeft} seconds." : null;
        }
    }
}
