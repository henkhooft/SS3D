using System;
using System.Collections.Generic;
using System.Linq;
using SS3D.Core;
using SS3D.Systems.Roles;
using SS3D.Systems.Rounds;
using SS3D.Systems.Tile;
using SS3D.Systems.Tile.SpawnPoints;
using UnityEngine;

namespace SS3D.Systems.Entities
{
    /// <summary>
    /// Server: picks where a spawning player's body (or observer ghost) is placed, and owns the per-job spawn turns
    /// that spread a job's players over its markers. <see cref="EntitySubSystem"/> owns one and delegates to it.
    /// </summary>
    internal sealed class SpawnPositionResolver
    {
        /// <summary>
        /// Operatives spawn on the map's Nuclear Operatives markers, spread over them in draw order.
        /// Crew with a job spawn on that job's markers, taking them in turn. Everyone else (or a job with no
        /// marker): the legacy inspector spawn transform; otherwise the first authored map spawn
        /// marker; otherwise the walkable deck nearest the hub transform (a map that has lost its markers, started
        /// with <see cref="RoundAdminAction.EditMapAnyway"/> to fix it); otherwise the hub transform itself (scene
        /// spawn points are gone after Phase 3h).
        /// </summary>
        private const int NoMarkerSearchRadius = 64;

        /// <summary>Server-only: bodies placed per job this round, so a job's players spread over its markers.</summary>
        private readonly Dictionary<string, int> _jobSpawnTurns = new(StringComparer.Ordinal);

        /// <summary>Round end: the next round's players start again from each job's first marker.</summary>
        public void Clear() => _jobSpawnTurns.Clear();

        /// <summary>
        /// Where <paramref name="player"/> spawns (see <see cref="NoMarkerSearchRadius"/> for the order).
        /// </summary>
        /// <param name="player">The spawning player.</param>
        /// <param name="spawnPoint">The legacy inspector spawn transform; may be null.</param>
        /// <param name="hubPosition">The hub transform's position.</param>
        public Vector3 Resolve(Player player, Transform spawnPoint, Vector3 hubPosition)
        {
            if (TryResolveOperativeSpawn(player, out Vector3 operativeSpawn))
            {
                return operativeSpawn;
            }

            if (TryResolveJobSpawn(player, out Vector3 jobSpawn))
            {
                return jobSpawn;
            }

            if (spawnPoint != null)
            {
                return spawnPoint.position;
            }

            if (SubSystems.TryGet(out TileSubSystem tile)
                && tile.SpawnPoints != null
                && tile.SpawnPoints.Count > 0)
            {
                return tile.SpawnPoints.Records[0].Position;
            }

            if (StationBoundsRescue.TryFindWalkableDeck(hubPosition, NoMarkerSearchRadius, out Vector3 deck))
            {
                return deck;
            }

            return hubPosition;
        }

        private bool TryResolveJobSpawn(Player player, out Vector3 position)
        {
            position = default;
            if (!SubSystems.TryGet(out RoleSubSystem roles) || !roles.TryGetRole(player, out RoleData role)
                || role == null || role.IsAntagonist
                || !SubSystems.TryGet(out TileSubSystem tile) || tile.SpawnPoints == null)
            {
                return false;
            }

            _jobSpawnTurns.TryGetValue(role.Name, out int turn);
            if (!tile.SpawnPoints.TryGetJobSpawn(role.Name, turn, out position))
            {
                return false;
            }

            _jobSpawnTurns[role.Name] = turn + 1;
            return true;
        }

        private static bool TryResolveOperativeSpawn(Player player, out Vector3 position)
        {
            position = default;
            if (!SubSystems.TryGet(out RoleSubSystem roles) || !roles.IsOperative(player)
                || !SubSystems.TryGet(out TileSubSystem tile) || tile.SpawnPoints == null)
            {
                return false;
            }

            List<SpawnPointRecord> markers = tile.SpawnPoints.Records
                .Where(record => record.Kind == SpawnPointKind.Antagonist
                    && record.AntagonistCategory == AntagonistSpawnCategory.NuclearOperatives)
                .ToList();
            if (markers.Count == 0)
            {
                return false;
            }

            int index = 0;
            for (int i = 0; i < roles.Operatives.Count; i++)
            {
                if (roles.Operatives[i] == player)
                {
                    index = i;
                    break;
                }
            }

            position = markers[index % markers.Count].Position;
            return true;
        }
    }
}
