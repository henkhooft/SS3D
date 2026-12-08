using SS3D.Systems.Rounds;

namespace SS3D.Systems.Entities
{
    /// <summary>
    /// Server rules for the lobby's Observe button (<c>observer.md</c> §2, <c>lobby.md</c> §7). Observing is immediate,
    /// before or during the round, but only while a station is loaded (lobby effort Decision 9): during the warmup
    /// before the round starts and while it runs. The lobby countdown runs with no station, so it can't be observed.
    /// </summary>
    public static class ObserveRules
    {
        /// <summary>The round states with a loaded station a ghost can enter.</summary>
        public static bool StationLoaded(RoundState state, StationLoadState load) =>
            (state is RoundState.WarmingUp or RoundState.Ongoing) && load == StationLoadState.Ready;

        /// <summary>Why an observe request is refused, or null when it is allowed.</summary>
        public static string Refusal(bool stationLoaded, bool hasEntity)
        {
            if (!stationLoaded) return "You can only observe once the station is loaded.";
            return hasEntity ? "You are already in the round." : null;
        }
    }
}
