using System;
using System.Collections.Generic;
using Coimbra;
using FishNet.Connection;
using FishNet.Object;
using SS3D.Attributes;
using SS3D.Core;
using SS3D.Logging;
using SS3D.Systems.Entities.Humanoid;
using SS3D.Systems.PlayerControl;
using SS3D.Systems.Rounds;
using UnityEngine;

namespace SS3D.Systems.Entities
{
    /// <summary>
    /// Respawn (<c>sandbox-server.md</c> §4): a ghost asks the server for a fresh body. The server checks
    /// <see cref="ServerSettings.RespawnEnabled"/> and the cooldown, despawns the ghost and runs the normal
    /// spawn path, so the player always gets a new body at a spawn point. The sandbox profile removes the previous corpse.
    /// </summary>
    public partial class EntitySubSystem
    {
        /// <summary>Server: respawn cooldowns and the corpses dead players left behind.</summary>
        private readonly PlayerDeathLedger _deaths = new();

        /// <summary>Client: fired when the server tells the local player when they may respawn (seconds from now).</summary>
        public event Action<int> LocalRespawnOffered;

        /// <summary>Client: fired when the local player respawned or the offer no longer applies.</summary>
        public event Action LocalRespawnWithdrawn;

        private static ServerSettings Settings => SubSystems.Get<ServerSettingsService>().Current;

        /// <summary>Server: a player's body died and their ghost took over; starts the cooldown and offers respawn.</summary>
        [Server]
        public void RecordPlayerDeath(Entity corpse, Entity ghost)
        {
            _deaths.AddCorpse(corpse);

            Player player = ghost != null && ghost.Mind != null ? ghost.Mind.player.Value : null;
            if (player == null)
                return;

            _deaths.RecordDeath(player.Ckey, corpse);
            ServerSettings settings = Settings;
            if (settings.RespawnEnabled && player.Owner != null && player.Owner.IsActive)
                TargetRespawnOffered(player.Owner, settings.RespawnCooldownSeconds);
        }

        [AuthorityCheck(AuthorityKind.ServerDerived)]
        [ServerRpc(RequireOwnership = false)]
        public void CmdRespawn(NetworkConnection conn = null) => TryRespawn(conn, out _);

        /// <summary>Server: replaces the caller's ghost with a fresh body; <paramref name="refusal"/> says why not.</summary>
        [Server]
        public bool TryRespawn(NetworkConnection conn, out string refusal)
        {
            Player player = SubSystems.Get<PlayerSubSystem>().GetPlayer(conn);
            TryGetSpawnedEntity(conn, out Entity current);
            bool isGhost = player != null && current != null && current.GetComponent<HumanoidGhostController>() != null;
            ServerSettings settings = Settings;
            bool ongoing = SubSystems.Get<RoundSubSystem>().CurrentRoundState == RoundState.Ongoing;
            int secondsLeft = player == null ? 0 : _deaths.SecondsLeft(player.Ckey, settings.RespawnCooldownSeconds);

            refusal = RespawnRules.Refusal(settings.RespawnEnabled, ongoing, isGhost, secondsLeft, IsObserver(player));
            if (refusal != null)
            {
                Log.Information(this, "Respawn refused for {ckey}: {reason}", Logs.ServerOnly, player?.Ckey, refusal);
                if (conn != null && conn.IsActive)
                    TargetRespawnRefused(conn, secondsLeft);
                return false;
            }

            _deaths.ForgetCooldown(player.Ckey);
            Entity body = ReplaceBody(player, current);
            if (body != null)
                _deaths.ServerReleasePreviousCorpse(player.Ckey, settings.RemoveCorpseOnRespawn, ServerManager);
            Log.Information(this, "Respawned {ckey} as {entity}", Logs.ServerOnly, player.Ckey, body != null ? body.name : "nothing");
            TargetRespawnWithdrawn(conn);
            return body != null;
        }

        /// <summary>Server: despawns <paramref name="current"/> (a ghost) and spawns a fresh body carrying its mind.</summary>
        [Server]
        private Entity ReplaceBody(Player player, Entity current)
        {
            Mind mind = current.Mind;
            _spawnedPlayers.Remove(current);
            current.SetMind(null);
            ServerManager.Despawn(current.NetworkObject);
            current.GameObject.Dispose(true);
            return SpawnPlayer(player, mind);
        }

#if UNITY_EDITOR
        /// <summary>
        /// Automation only, with <see cref="SpawnBodyForTesting"/>: takes a living player's body away,
        /// skipping the respawn rules, so each PlayMode scenario starts from an undamaged, empty-handed body.
        /// Despawns like round end does, without clearing the mind first: removing ownership and
        /// despawning a Human in one tick makes the host client fail its nested spawns. Also clears observer
        /// status, so a scenario that observed does not leave the next one unable to respawn.
        /// </summary>
        [Server]
        public Mind DespawnBodyForTesting(Player player)
        {
            if (player != null)
                _observerCkeys.Remove(player.Ckey);

            Entity current = GetSpawnedEntity(player);
            if (current == null)
                return null;

            Mind mind = current.Mind;
            _spawnedPlayers.Remove(current);
            ServerManager.Despawn(current.NetworkObject);
            current.GameObject.Dispose(true);
            return mind;
        }

        /// <summary>Automation only: spawns a player's body at a job spawn with <paramref name="mind"/>.</summary>
        [Server]
        public Entity SpawnBodyForTesting(Player player, Mind mind) => SpawnPlayer(player, mind);
#endif

        [TargetRpc]
        private void TargetRespawnOffered(NetworkConnection conn, int secondsFromNow) => LocalRespawnOffered?.Invoke(secondsFromNow);

        [TargetRpc]
        private void TargetRespawnRefused(NetworkConnection conn, int secondsLeft)
        {
            if (secondsLeft > 0)
                LocalRespawnOffered?.Invoke(secondsLeft);
        }

        [TargetRpc]
        private void TargetRespawnWithdrawn(NetworkConnection conn) => LocalRespawnWithdrawn?.Invoke();
    }
}
