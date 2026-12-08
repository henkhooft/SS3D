using System.Collections.Generic;
using FishNet.Managing.Server;
using SS3D.Logging;
using SS3D.Systems.Combat;
using UnityEngine;

namespace SS3D.Systems.Entities
{
    /// <summary>
    /// What <see cref="EntitySubSystem"/>'s human prefab list offers besides a player's body: the ghost a body leaves
    /// behind, and a mindless combat dummy. The subsystem passes its list in and delegates to these.
    /// </summary>
    internal static class HumanPrefabs
    {
        /// <summary>The ghost prefab of the first human prefab that has one, or null.</summary>
        public static GameObject FindGhost(IReadOnlyList<Entity> humanPrefabs)
        {
            if (humanPrefabs == null)
            {
                return null;
            }

            foreach (Entity prefab in humanPrefabs)
            {
                if (prefab is Human human && human.Ghost != null)
                {
                    return human.Ghost;
                }
            }

            return null;
        }

        /// <summary>
        /// Spawns a mindless Human for combat/interaction testing. Server-owned; no mind or loadout.
        /// </summary>
        /// <param name="logContext">The sender of the log lines.</param>
        public static Entity ServerSpawnCombatDummy(IReadOnlyList<Entity> humanPrefabs, ServerManager serverManager,
            Vector3 position, Quaternion rotation, object logContext)
        {
            if (humanPrefabs == null || humanPrefabs.Count == 0)
            {
                Log.Error(logContext, "No human prefab configured on EntitySubSystem", Logs.ServerOnly);
                return null;
            }

            Entity prefab = humanPrefabs[0];
            Entity entity = UnityEngine.Object.Instantiate(prefab, position, rotation);
            serverManager.Spawn(entity.NetworkObject);

            if (!entity.TryGetComponent(out CombatDummyBootstrap bootstrap))
            {
                bootstrap = entity.gameObject.AddComponent<CombatDummyBootstrap>();
            }

            bootstrap.ConfigureAsDummy();
            bootstrap.EquipArmorTestLoadout();

            Log.Information(logContext, "Spawned combat dummy at {position}", Logs.ServerOnly, position);
            return entity;
        }
    }
}
