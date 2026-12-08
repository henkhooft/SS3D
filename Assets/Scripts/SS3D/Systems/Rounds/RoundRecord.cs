using System;
using System.Collections.Generic;
using System.Linq;
using SS3D.Core;
using SS3D.Systems.Entities;
using SS3D.Systems.Entities.Humanoid;
using SS3D.Systems.Persistence;
using SS3D.Systems.Roles;

namespace SS3D.Systems.Rounds
{
    /// <summary>
    /// What a round end reads from the world and leaves behind: the roster and mode name on its
    /// <see cref="RoundOutcome"/>, and the line appended to the persisted round history. Stateless;
    /// <see cref="RoundSubSystem"/> delegates to it when it builds and records an outcome. Server only.
    /// </summary>
    internal static class RoundRecord
    {
        /// <summary>The gamemode asset name, as players know the mode.</summary>
        public static string ModeDisplayName(string gamemodeName) =>
            gamemodeName switch
            {
                null or "" or "unknown" => "",
                "Extended" => "Extended",
                _ when gamemodeName.IndexOf("nuke", StringComparison.OrdinalIgnoreCase) >= 0 => "Nuclear Emergency",
                _ => gamemodeName,
            };

        /// <summary>Everyone who took a body, as their current body stands: a ghost counts as dead; observers are left out.</summary>
        public static List<RoundOutcomePlayer> CollectRoster()
        {
            List<RoundOutcomePlayer> roster = new();
            if (!SubSystems.TryGet(out EntitySubSystem entities))
                return roster;

            SubSystems.TryGet(out RoleSubSystem roles);
            foreach (Entity entity in entities.SpawnedPlayers)
            {
                Player player = entity != null && entity.Mind != null ? entity.Mind.player.Value : null;
                // Observers never took a body; the summary shows them as not having played.
                if (player == null || entities.IsObserver(player))
                    continue;

                roster.Add(new RoundOutcomePlayer
                {
                    Ckey = player.Ckey,
                    Name = entity.Mind.DisplayName,
                    Job = roles != null && roles.TryGetRole(player, out RoleData role) ? role.Name : "",
                    Alive = entity.GetComponent<HumanoidGhostController>() == null,
                    Antagonist = roles != null && roles.IsOperative(player),
                });
            }

            return roster;
        }

        /// <summary>Appends the ended round to the persisted round history; no-op without persistence.</summary>
        /// <param name="fellBackToExtended">The squad draw ran the round as Extended.</param>
        /// <param name="playerCount">Clients connected to the server as the round ended.</param>
        public static void AppendHistory(RoundOutcome outcome, bool fellBackToExtended, int playerCount)
        {
            if (!SubSystems.TryGet(out PersistenceSubSystem persistenceSubSystem))
            {
                return;
            }

            string mapId = SubSystems.TryGet(out Tile.TileSubSystem tileSubSystem) && tileSubSystem.CurrentMap != null
                ? tileSubSystem.CurrentMap.gameObject.name
                : string.Empty;

            persistenceSubSystem.AppendRoundHistory(new RoundHistoryEntry
            {
                timestamp = DateTime.UtcNow.ToString("o"),
                gamemode = outcome.Mode,
                mapId = mapId,
                playerCount = playerCount,
                durationSeconds = outcome.DurationSeconds,
                fallbackMap = fellBackToExtended,
                trigger = outcome.Trigger.ToString(),
                winner = outcome.Winner.ToString(),
                operativeCkeys = outcome.Players.Where(p => p.Antagonist).Select(p => p.Ckey).ToArray(),
            });
        }
    }
}
