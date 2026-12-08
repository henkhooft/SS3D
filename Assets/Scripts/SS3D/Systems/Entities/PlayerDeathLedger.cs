using System;
using System.Collections.Generic;
using Coimbra;
using FishNet.Managing.Server;
using UnityEngine;

namespace SS3D.Systems.Entities
{
    /// <summary>
    /// Server: what players' deaths leave behind until they respawn or the round ends: the respawn cooldown, the
    /// corpses still in the world and each player's latest corpse. <see cref="EntitySubSystem"/> owns one and delegates
    /// its respawn bookkeeping to it; the RPCs and the respawn itself stay on the subsystem.
    /// </summary>
    internal sealed class PlayerDeathLedger
    {
        private readonly RespawnCooldown _respawnCooldown = new();

        /// <summary>
        /// Bodies left behind by dead players. They leave <c>EntitySubSystem._spawnedPlayers</c> when the ghost takes
        /// over, so round end despawns them from here, or every death would leak a body into the next round.
        /// </summary>
        private readonly List<Entity> _corpses = new();
        private readonly Dictionary<string, Entity> _previousCorpseByPlayer = new(StringComparer.Ordinal);

        private static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>Server: keeps <paramref name="corpse"/> so round end despawns it; null is ignored.</summary>
        public void AddCorpse(Entity corpse)
        {
            if (corpse != null)
                _corpses.Add(corpse);
        }

        /// <summary>Server: starts <paramref name="ckey"/>'s respawn cooldown and remembers their corpse, if any.</summary>
        public void RecordDeath(string ckey, Entity corpse)
        {
            if (corpse != null)
                _previousCorpseByPlayer[ckey] = corpse;

            _respawnCooldown.RecordDeath(ckey, Now);
        }

        /// <summary>Whole seconds until <paramref name="ckey"/> may respawn; 0 when allowed or never died.</summary>
        public int SecondsLeft(string ckey, int cooldownSeconds) => _respawnCooldown.SecondsLeft(ckey, Now, cooldownSeconds);

        /// <summary>Server: <paramref name="ckey"/> respawned; their cooldown no longer applies.</summary>
        public void ForgetCooldown(string ckey) => _respawnCooldown.Forget(ckey);

        /// <summary>
        /// Server, after a respawn: forgets <paramref name="ckey"/>'s previous corpse, and despawns it when
        /// <paramref name="removeCorpse"/> (the sandbox profile).
        /// </summary>
        public void ServerReleasePreviousCorpse(string ckey, bool removeCorpse, ServerManager serverManager)
        {
            if (_previousCorpseByPlayer.Remove(ckey, out Entity corpse)
                && removeCorpse && corpse != null)
            {
                _corpses.Remove(corpse);
                if (corpse.IsSpawned)
                    serverManager.Despawn(corpse.NetworkObject);
                corpse.GameObject.Dispose(true);
            }
        }

        /// <summary>Server, round end: forgets every cooldown.</summary>
        public void ClearCooldowns() => _respawnCooldown.Clear();

        /// <summary>Server, round end: despawns every corpse still in the world.</summary>
        public void ServerDespawnCorpses(ServerManager serverManager)
        {
            foreach (Entity corpse in _corpses)
            {
                if (corpse == null || !corpse.IsSpawned)
                    continue;

                serverManager.Despawn(corpse.NetworkObject);
                corpse.GameObject.Dispose(true);
            }

            _corpses.Clear();
            _previousCorpseByPlayer.Clear();
        }
    }
}
