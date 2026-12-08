using System.Linq;
using SS3D.Systems.Combat;
using SS3D.Systems.Entities.Humanoid;
using SS3D.Systems.Entities.Humanoid.Body;
using SS3D.Systems.Inventory.Containers;
using SS3D.Systems.Inventory.Items;
using UnityEngine;

namespace SS3D.Systems.Health
{
    /// <summary>
    /// Server: how one <see cref="HumanHealthController"/> meets a hit before and after its damage lands. Owns where the
    /// hit came from (<see cref="NotedHitFrom"/>), the chest collider hit resolution reads, worn armor's absorption and
    /// stun blocking, and the body's reaction (stagger, flinch, sprint trip). The controller delegates to it.
    /// </summary>
    internal sealed class HealthHitResponse
    {
        private readonly HumanHealthController _host;
        private Collider _chestZoneCollider;
        private bool _chestZoneColliderResolved;
        private Vector3 _hitFrom;
        private int _hitFromFrame = -1;
        private Ragdoll _ragdoll;
        private HumanoidBodyStateMachine _bodyState;
        private HumanoidCombatController _combatController;

        public HealthHitResponse(HumanHealthController host)
        {
            _host = host;
        }

        /// <summary>
        /// The chest zone's collider, found once: the chest is never severed, and hit resolution reads it on every
        /// round (<see cref="ZoneTargetResolver.LateralSide(HumanHealthController, Vector3)"/>). Null if the body has none.
        /// </summary>
        public Collider ChestZoneCollider
        {
            get
            {
                if (!_chestZoneColliderResolved)
                {
                    _chestZoneCollider = FindChestZoneCollider();
                    _chestZoneColliderResolved = true;
                }

                return _chestZoneCollider;
            }
        }

        private Collider FindChestZoneCollider()
        {
            ZoneTargetCollider[] colliders = _host.GetComponentsInChildren<ZoneTargetCollider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i].Zone == BodyZone.Chest && colliders[i].TryGetComponent(out Collider physicsCollider))
                {
                    return physicsCollider;
                }
            }

            return null;
        }

        /// <summary>Where the hit about to land this frame comes from (the attacker's hand or muzzle): its reaction pushes away from it.</summary>
        public void NoteHitFrom(Vector3 origin)
        {
            _hitFrom = origin;
            _hitFromFrame = Time.frameCount;
        }

        private Vector3? HitFrom() => NotedHitFrom;

        /// <summary>Where the hit landing this frame came from, if its attacker said (<see cref="NoteHitFrom"/>).</summary>
        public Vector3? NotedHitFrom => _hitFromFrame == Time.frameCount ? _hitFrom : null;

        /// <summary>
        /// The body's reaction to a hit, from its damage before armor (combat.md §5): a heavy hit staggers a standing
        /// body, any other hit only flinches it, and a hit on a wounded leg trips a sprinting one (health.md §5).
        /// Ragdolled bodies don't react.
        /// </summary>
        public void ApplyHitReaction(BodyZone zone, WoundSeverity before, float preArmor, bool deathTriggered)
        {
            if (_ragdoll == null)
            {
                _ragdoll = _host.GetComponent<Ragdoll>();
            }

            if (deathTriggered || (_ragdoll != null && _ragdoll.Presentation.IsRagdolled()))
            {
                return;
            }

            if (_bodyState == null)
            {
                _bodyState = _host.GetComponent<HumanoidBodyStateMachine>();
            }

            bool standing = _ragdoll == null || _ragdoll.Presentation == BodyPresentationState.Locomotion;
            if (standing && _ragdoll != null && _bodyState != null
                && HitReaction.ShouldTrip(zone, before, _bodyState.Snapshot.MovementSpeed))
            {
                _ragdoll.ServerKnockdownAtLeast(HealthConstants.SprintTripSeconds);
                return;
            }

            if (_combatController == null)
            {
                _combatController = _host.GetComponent<HumanoidCombatController>();
            }

            if (standing && HitReaction.IsStagger(preArmor) && _combatController != null)
            {
                float t = Mathf.Clamp01(preArmor / (HealthConstants.HeavyHitStaggerDamage * 2f));
                // Keep stagger through most of the flinch clip so Additive Flinch weight can lerp out softly.
                _combatController.OnHitReceived(Mathf.Lerp(0.55f, 0.85f, t), HitFrom());
                return;
            }

            _bodyState?.ApplyFlinch(HitReaction.FlinchStrength(preArmor), HitFrom());
        }

        /// <summary>
        /// Runs incoming damage through every worn armor piece covering this zone before it reaches
        /// the limb model (Documents/design/armor.md §2). Pieces are layered outermost first — each
        /// one's absorption reduces the running remainder before the next piece sees it. Damage left
        /// after every layer punctures the outermost sealed piece covering the zone (armor.md §3).
        /// </summary>
        public static (float Brute, float Burn) ApplyArmorAbsorption(HumanInventory inventory, BodyZone zone, float brute, float burn)
        {
            if (inventory == null)
            {
                return (brute, burn);
            }

            SealedGearItemExtension outermostSeal = null;

            foreach (AttachedContainer container in inventory.Containers
                .Where(worn => worn.Type.IsWornSlot())
                .OrderBy(worn => ArmorSimulation.LayerRank(worn.Type)))
            {
                foreach (Item item in container.Items)
                {
                    if (!item.TryGetComponent(out ArmorItemExtension armor) || !armor.Profile.CoveredZones.Contains(zone))
                    {
                        continue;
                    }

                    if (outermostSeal == null)
                    {
                        item.TryGetComponent(out outermostSeal);
                    }

                    (brute, burn) = armor.ServerAbsorb(brute, burn);
                }
            }

            if (outermostSeal != null && ArmorSimulation.ReachesLimb(brute, burn))
            {
                outermostSeal.ServerBreach();
            }

            return (brute, burn);
        }

        /// <summary>Whether an intact worn piece with <see cref="ArmorProfile.BlocksStun"/> covers this zone.</summary>
        public static bool ZoneBlocksStun(HumanInventory inventory, BodyZone zone)
        {
            if (inventory == null)
            {
                return false;
            }

            foreach (AttachedContainer container in inventory.Containers.Where(worn => worn.Type.IsWornSlot()))
            {
                foreach (Item item in container.Items)
                {
                    if (item.TryGetComponent(out ArmorItemExtension armor)
                        && armor.Profile.BlocksStun
                        && armor.Integrity > 0f
                        && armor.Profile.CoveredZones.Contains(zone))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
