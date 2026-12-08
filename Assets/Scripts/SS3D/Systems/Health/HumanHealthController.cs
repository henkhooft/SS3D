using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using System.Linq;
using SS3D.Core;
using SS3D.Core.Behaviours;
using SS3D.Interactions.Interfaces;
using SS3D.Systems.Atmospherics;
using SS3D.Systems.Atmospherics.Jobs;
using SS3D.Systems.Atmospherics.Pipes;
using SS3D.Systems.Audio;
using SS3D.Systems.Combat;
using SS3D.Systems.Entities;
using SS3D.Systems.Entities.Humanoid;
using SS3D.Systems.Entities.Humanoid.Body;
using SS3D.Systems.Inventory.Containers;
using SS3D.Systems.Inventory.Items;
using SS3D.Systems.ScreenEffects;
using SS3D.Systems.Screens;
using SS3D.Systems.Tile;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SS3D.Systems.Health
{
    /// <summary>
    /// Server-authoritative health controller for humanoids. Owns zone damage, organs, and systemic pools.
    /// </summary>
    public class HumanHealthController : NetworkActor, IDamageNotifier
    {
        private readonly ZoneDamageState[] _zones = new ZoneDamageState[HealthConstants.ZoneCount];
        private readonly List<OrganState> _organs = new();
        private OrganState[] _organBuffer = System.Array.Empty<OrganState>();
        private readonly List<IHealthEffectModifier> _modifiers = new();

        private SystemicPools _pools = SystemicPools.Default;
        private ShockState _shock = ShockState.None;
        private float _unsteadyUntil;
        /// <summary>Held Downed until treated in full (<see cref="ForceDowned"/>).</summary>
        private bool _heldDown;
        private Entity _entity;
        private WoundVfx _woundVfx;
        private HumanAnatomyController _anatomy;
        private Ragdoll _ragdoll;
        private HumanInventory _inventory;
        private EvaGearController _evaGear;
        private bool _deathTriggered;
        private HealthBodyPresentation _presentation;
        private HealthHitResponse _hitResponse;
        private HealthEnvironmentCoupling _environmentCoupling;

        private HealthBodyPresentation Presentation => _presentation ??= new HealthBodyPresentation(GetComponent<Ragdoll>());
        private HealthHitResponse HitResponse => _hitResponse ??= new HealthHitResponse(this);
        private HealthEnvironmentCoupling EnvironmentCoupling =>
            _environmentCoupling ??= new HealthEnvironmentCoupling(this, _zones, _organs);
        private readonly HealthLocalFeedback _localFeedback = new();
        private readonly HealthVocalAudio _vocalAudio = new();

        private readonly SyncVar<HealthSnapshot> _snapshot = new(HealthSnapshot.Default);

        private readonly SyncVar<HealthDebugDetail> _debugDetail = new();

        /// <summary>
        /// Raised whenever the synced snapshot is assigned — from SyncVar OnChange and from
        /// <see cref="PublishSnapshot"/> on the host (FishNet may skip OnChange for server assigns).
        /// Main HUD and other local-owner consumers subscribe here.
        /// </summary>
        public event Action<HealthSnapshot> SnapshotChanged;

        /// <summary>
        /// Server only: raised when a hit lands (brute or burn above zero). Timed steps cancel on it
        /// (<see cref="SS3D.Interactions.DelayedInteraction.CancelOnDamage"/>).
        /// </summary>
        public event Action ServerDamaged;

        public HealthSnapshot Snapshot => _snapshot.Value;

        public HealthDebugDetail DebugDetail => _debugDetail.Value;

        /// <summary>
        /// The chest zone's collider, found once (<see cref="HealthHitResponse.ChestZoneCollider"/>). Null if the body has none.
        /// </summary>
        public Collider ChestZoneCollider => HitResponse.ChestZoneCollider;

        public float GetStoredOrganFunction(OrganType type)
        {
            for (int i = 0; i < _organs.Count; i++)
            {
                if (_organs[i].Type == type)
                {
                    return _organs[i].FunctionPercent;
                }
            }

            return 100f;
        }

        /// <summary>
        /// Relative brute damage (0..1) for a body zone, normalised against the disabled threshold.
        /// Replaces the legacy FootBodyPart.RelativeDamage the gait/limp presentation used to read.
        /// </summary>
        public float GetZoneBruteFraction(BodyZone zone)
        {
            int index = (int)zone;
            if (index < 0 || index >= _zones.Length)
            {
                return 0f;
            }

            float fraction = _zones[index].Brute / HealthConstants.DisabledThreshold;
            return fraction < 0f ? 0f : (fraction > 1f ? 1f : fraction);
        }

        protected override void OnStart()
        {
            base.OnStart();
            InitializeDefaults();
            _entity = GetComponent<Entity>();
            _inventory = GetComponent<HumanInventory>();
            _evaGear = GetComponent<EvaGearController>();
            _woundVfx = GetComponent<WoundVfx>();
            if (_woundVfx == null)
            {
                _woundVfx = gameObject.AddComponent<WoundVfx>();
            }

            _anatomy = GetComponent<HumanAnatomyController>();
            if (_anatomy == null)
            {
                _anatomy = gameObject.AddComponent<HumanAnatomyController>();
            }

            _anatomy.Initialize(this);
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (_entity != null)
            {
                _entity.OnMindChanged += HandleMindChangedForLocalFeedback;
                InitialAssignLocalFeedback();
            }

            _woundVfx?.ApplySnapshot(_snapshot.Value);
            ApplySeveranceVisualsFromSnapshot(_snapshot.Value);
            _localFeedback.ApplyScreenEffectsFromSnapshot(_entity, _snapshot.Value);
        }

        /// <summary>
        /// Server: every spawned body with health, so a blast finds them without a scene scan (tech-debt P2.5; P6.4
        /// generalizes this into a registry).
        /// </summary>
        public static IReadOnlyCollection<HumanHealthController> ServerInstances => ServerBodies;

        private static readonly HashSet<HumanHealthController> ServerBodies = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetServerBodies() => ServerBodies.Clear();

        /// <summary>Every body ticks on one shared channel of <see cref="SimulationClock"/>; map loads don't pause it.</summary>
        private static SimulationChannel HealthChannel =>
            SimulationClock.GetOrCreate("health", HealthConstants.TickIntervalSeconds, pausedByWorldSuspension: false);

        /// <summary>Every enabled body on this peer (debug overlay, console targets); <see cref="ServerInstances"/> is the server's spawned set.</summary>
        protected override void OnEnabled()
        {
            base.OnEnabled();
            SceneRegistry<HumanHealthController>.Register(this);
        }

        protected override void OnDisabled()
        {
            SceneRegistry<HumanHealthController>.Unregister(this);
            base.OnDisabled();
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            ServerBodies.Remove(this);
            HealthChannel.Unsubscribe(HandleHealthTick);
            if (_ragdoll != null)
            {
                _ragdoll.OnKnockdownChanged -= HandleKnockdownChanged;
            }
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            ServerBodies.Add(this);
            if (_ragdoll == null)
            {
                _ragdoll = GetComponent<Ragdoll>();
            }

            if (_ragdoll != null)
            {
                _ragdoll.OnKnockdownChanged += HandleKnockdownChanged;
            }

            HealthChannel.Subscribe(HandleHealthTick);
            EnsureBuiltinOrgans();
            OrganSimulation.EnsureDefaultOrgans(_organs);
            PublishSnapshot();
        }

        protected override void OnDestroyed()
        {
            ServerBodies.Remove(this);
            HealthChannel.Unsubscribe(HandleHealthTick);
            if (_entity != null)
            {
                _entity.OnMindChanged -= HandleMindChangedForLocalFeedback;
            }

            _localFeedback.ClearScreenEffectsIfDriving();

            base.OnDestroyed();
        }

        private void InitializeDefaults()
        {
            for (int i = 0; i < _zones.Length; i++)
            {
                _zones[i] = ZoneDamageState.Default;
            }

            _pools = SystemicPools.Default;
            _shock = ShockState.None;
        }

        public void RegisterOrgan(OrganInstance organ)
        {
            if (_organs.Exists(o => o.Type == organ.Type))
            {
                return;
            }

            _organs.Add(OrganState.Default(organ.Type));
        }

        public void UnregisterOrgan(OrganInstance organ)
        {
            _organs.RemoveAll(o => o.Type == organ.Type);
        }

        public void RegisterModifier(IHealthEffectModifier modifier)
        {
            if (!_modifiers.Contains(modifier))
            {
                _modifiers.Add(modifier);
            }
        }

        public void UnregisterModifier(IHealthEffectModifier modifier)
        {
            _modifiers.Remove(modifier);
        }

        /// <summary>Where the hit about to land this frame comes from (the attacker's hand or muzzle): its reaction pushes away from it.</summary>
        [Server]
        public void ServerNoteHitFrom(Vector3 origin) => HitResponse.NoteHitFrom(origin);

        /// <summary>Where the hit landing this frame came from, if its attacker said (<see cref="ServerNoteHitFrom"/>).</summary>
        public Vector3? NotedHitFrom => HitResponse.NotedHitFrom;

        protected override void OnAwake()
        {
            base.OnAwake();
            _snapshot.OnChange += SyncSnapshot;
        }

        [Server]
        public void ApplyDamage(BodyZone zone, MeleeDamagePacket packet)
        {
            ApplyDamage(zone, packet.Brute, packet.Burn, packet.Side, packet.BruteType);

            if (packet.CanSever)
            {
                TrySeverZone(zone);
            }
        }

        [Server]
        public void ApplyDamage(
            BodyZone zone,
            float brute,
            float burn,
            HitSide side = HitSide.Center,
            BruteType bruteType = BruteType.Blunt)
        {
            if (EntityInvincibility.IsInvincible(this))
            {
                return;
            }

            int index = (int)zone;
            if (index < 0 || index >= _zones.Length)
            {
                return;
            }

            float incomingBrute = brute;
            float incomingBurn = burn;
            (brute, burn) = HealthHitResponse.ApplyArmorAbsorption(_inventory, zone, brute, burn);

            ZoneDamageState state = _zones[index];
            WoundSeverity before = HealthSimulation.ApplyZoneHit(ref state, zone, brute, burn, bruteType);
            _zones[index] = state;
            _shock = ShockSimulation.AddPain(_shock, ShockSimulation.HitPain(
                zone, brute, burn, incomingBrute - brute, incomingBurn - burn, before, state.Severity));
            OrganSimulation.ApplyZoneDamageToOrgans(zone, brute, burn, _organs, side);

            PublishSnapshot((zone, before, state));

            // Only a heavy hit cancels what the victim is doing; an ordinary one only flinches (combat.md §5).
            float preArmor = incomingBrute + incomingBurn;
            if (HitReaction.IsStagger(preArmor))
            {
                ServerDamaged?.Invoke();
            }

            // Dead / unminded corpses must not flash the ghost's screen — Owner may still be valid
            // briefly if SetMind(null) has not run yet; never TargetRpc after death latch.
            if (brute + burn > 0f
                && Owner.IsValid
                && !_deathTriggered
                && _snapshot.Value.State != HealthState.Dead)
            {
                RpcHitFlash(Owner, HitReaction.ViewKickAmplitude(preArmor));
            }

            if (preArmor > 0f)
            {
                HitResponse.ApplyHitReaction(zone, before, preArmor, _deathTriggered);
            }

            if (brute >= HealthConstants.BloodSprayMinBrute)
            {
                float intensity = Mathf.Clamp01(brute / HealthConstants.BloodSprayFullBrute);
                RpcBloodImpactBurst(zone, intensity);
                _vocalAudio.PlayHitImpact(this, intensity);
                _vocalAudio.TryPainScream(Transform.position, brute, MayVocalize());
            }
        }

        /// <summary>Whether an intact worn piece with <see cref="ArmorProfile.BlocksStun"/> covers this zone.</summary>
        [Server]
        public bool ServerZoneBlocksStun(BodyZone zone) => HealthHitResponse.ZoneBlocksStun(_inventory, zone);

        [Server]
        public void ApplyTreatment(BodyZone zone, float bruteHeal = 0f, float burnHeal = 0f, bool stopBleeding = false, bool applySplint = false)
        {
            int index = (int)zone;
            if (index < 0 || index >= _zones.Length)
            {
                return;
            }

            ZoneDamageState state = _zones[index];
            state.Brute = Mathf.Max(0f, state.Brute - bruteHeal);
            state.Burn = Mathf.Max(0f, state.Burn - burnHeal);

            if (stopBleeding)
            {
                state.BleedingRate = 0f;
            }

            if (applySplint && !state.IsSevered)
            {
                state.IsSplinted = true;
            }

            HealthSimulation.RefreshZoneDerivedState(ref state, zone);
            if (!stopBleeding)
            {
                HealthSimulation.RefreshBleeding(ref state, zone);
            }

            _zones[index] = state;

            PublishSnapshot();
        }

        /// <summary>
        /// Another player pulled this body up (<see cref="Interactions.HelpUpInteraction"/>): shock drops under the stand
        /// line and the body is unsteady for a few seconds. Refused when the rules no longer allow it.
        /// </summary>
        [Server]
        public bool ServerHelpUp()
        {
            if (!ShockSimulation.CanBeHelpedUp(_snapshot.Value))
            {
                return false;
            }

            _shock = ShockSimulation.HelpUp(_shock);
            _unsteadyUntil = Time.time + HealthConstants.UnsteadySeconds;
            PublishSnapshot();
            return true;
        }

        [Server]
        public void ApplyBloodTransfusion(float bloodRestore = HealthConstants.TransfusionBloodRestore)
        {
            _pools = HealthSimulation.ApplyBloodTransfusion(_pools, bloodRestore, HealthSimulation.BloodCapacity(_zones));
            PublishSnapshot();
        }

        /// <summary>
        /// Sets the blood ratio outright (0–1). Testing tool: the <c>blood</c> console command. Returns false, changing
        /// nothing, on an invincible body.
        /// </summary>
        [Server]
        public bool SetBloodVolumeRatio(float ratio)
        {
            if (EntityInvincibility.IsInvincible(this))
            {
                return false;
            }

            _pools.BloodVolumeRatio = Mathf.Clamp01(ratio);
            PublishSnapshot();
            return true;
        }

        [Server]
        public void ApplyOxyRelief(float oxyRelief = HealthConstants.OxygenTankOxyRelief)
        {
            _pools = HealthSimulation.ApplyOxyRelief(_pools, oxyRelief);
            PublishSnapshot();
        }

        /// <summary>
        /// Forces the canonical brain-death trigger (Documents/design/health.md — death has
        /// exactly one trigger, brain function reaching zero) instead of ghosting the entity
        /// directly. Used by admin tooling so it doesn't bypass health state.
        /// </summary>
        [Server]
        public void ForceBrainDeath()
        {
            OrganSimulation.SetOrganFunction(_organs, OrganType.Brain, 0f);
            PublishSnapshot();
            TriggerDeath();
        }

        [Server]
        public void ApplyAntitoxin(float toxinReduction = HealthConstants.AntitoxinReduction)
        {
            _pools = HealthSimulation.ApplyAntitoxin(_pools, toxinReduction);
            PublishSnapshot();
        }

        [Server]
        public void ApplyCpr()
        {
            _pools = HealthSimulation.ApplyOxyRelief(_pools, HealthConstants.CprOxyRelief);
            PublishSnapshot();
        }

        /// <summary>
        /// Puts the body Downed through shock and keeps it there until <see cref="RestoreSystemicPools"/> (a full heal).
        /// Testing tool: the <c>down</c> console command.
        /// </summary>
        [Server]
        public void ForceDowned()
        {
            _heldDown = true;
            _shock.Shock = Mathf.Max(_shock.Shock, HealthConstants.ShockDownedThreshold);
            PublishSnapshot();
        }

        [Server]
        public void RestoreSystemicPools()
        {
            _heldDown = false;
            _pools = SystemicPools.Default;
            _shock = ShockState.None;
            PublishSnapshot();
        }

        [Server]
        public void RestoreOrgans()
        {
            for (int i = 0; i < _organs.Count; i++)
            {
                OrganState organ = _organs[i];
                organ.FunctionPercent = 100f;
                organ.IsCritical = false;
                _organs[i] = organ;
            }

            PublishSnapshot();
        }

        [Server]
        public DefibrillatorOutcome TryDefibrillate(BodyZone zone)
        {
            DefibrillatorOutcome outcome = HealthSimulation.ApplyDefibrillation(zone, _organs, _zones, out float burnApplied);
            if (burnApplied > 0f)
            {
                int chestIndex = (int)BodyZone.Chest;
                ZoneDamageState chest = _zones[chestIndex];
                HealthSimulation.RefreshBleeding(ref chest, BodyZone.Chest);
                _zones[chestIndex] = chest;
            }

            PublishSnapshot();
            return outcome;
        }

        [Server]
        public bool TrySeverZone(BodyZone zone, bool force = false)
        {
            if (!force && EntityInvincibility.IsInvincible(this))
            {
                return false;
            }

            if (!HealthSimulation.IsSeverableZone(zone))
            {
                return false;
            }

            int index = (int)zone;
            if (index < 0 || index >= _zones.Length)
            {
                return false;
            }

            ZoneDamageState state = _zones[index];
            if (state.IsSevered)
            {
                return false;
            }

            if (!force && state.Severity < WoundSeverity.Disabled)
            {
                return false;
            }

            WoundSeverity before = state.Severity;
            HealthSimulation.ApplySeverance(ref state);
            _zones[index] = state;
            _shock = ShockSimulation.AddPain(_shock, ShockSimulation.TierSpikes(zone, before, WoundSeverity.Severed));

            _anatomy.ExecuteServerSeverance(zone);
            RpcApplySeveranceVisuals(zone);
            RpcBloodImpactBurst(zone, 1f);
            PublishSnapshot();
            return true;
        }

        [ObserversRpc(RunLocally = true)]
        private void RpcApplySeveranceVisuals(BodyZone zone)
        {
            _anatomy?.ApplyVisualSeverance(zone);
        }

        [ObserversRpc(RunLocally = true)]
        private void RpcBloodImpactBurst(BodyZone zone, float intensity)
        {
            _woundVfx?.PlayImpactBurst(zone, intensity);
        }

        /// <summary>Dead, unconscious and ragdolled bodies don't vocalize; flesh impact sounds still play.</summary>
        private bool MayVocalize()
        {
            if (_deathTriggered || _snapshot.Value.State == HealthState.Dead || !_snapshot.Value.IsConscious)
            {
                return false;
            }

            if (_ragdoll == null)
            {
                _ragdoll = GetComponent<Ragdoll>();
            }

            return _ragdoll == null || !_ragdoll.Presentation.IsRagdolled();
        }

        [Server]
        public void TickHealth(float atmosphereO2 = 1f, float toxinIntake = HealthConstants.BaseToxinIntake)
        {
            OrganSimulation.TickOrganFunction(_pools, _organs);
            _pools = HealthSimulation.TickPools(_pools, _zones, _organs, atmosphereO2, toxinIntake);

            if (_modifiers.Count > 0)
            {
                // One copy per tick, into a reused buffer: modifiers read organ state and their writes were never kept.
                if (_organBuffer.Length != _organs.Count)
                    _organBuffer = new OrganState[_organs.Count];

                _organs.CopyTo(_organBuffer);
                for (int i = 0; i < _modifiers.Count; i++)
                {
                    _modifiers[i].ApplyTick(ref _pools, _organBuffer);
                }
            }

            _shock = ShockSimulation.Tick(_shock, ShockSimulation.Floor(_zones, _pools.BloodVolumeRatio));
            if (_heldDown)
            {
                _shock.Shock = Mathf.Max(_shock.Shock, HealthConstants.ShockDownedThreshold);
            }

            PublishSnapshot();
            if (MayVocalize())
            {
                _vocalAudio.Tick(Transform.position, _snapshot.Value);
            }

            if (_snapshot.Value.State == HealthState.Dead)
            {
                TriggerDeath();
            }
        }

        private void HandleHealthTick()
        {
            if (!IsServerInitialized || _deathTriggered)
            {
                return;
            }

            EnvironmentCoupling.TickHealthFromEnvironment(_inventory, _evaGear);
        }

        [Server]
        private void TriggerDeath()
        {
            if (_deathTriggered)
            {
                return;
            }

            _deathTriggered = true;

            if (TryGetComponent(out Human human))
            {
                human.Kill();
            }
        }

        [Server]
        private void PublishSnapshot()
        {
            PublishSnapshot(armDropHit: null);
        }

        /// <param name="armDropHit">The hit just landed, if any: it may drop what that arm's hand holds.</param>
        [Server]
        private void PublishSnapshot((BodyZone Zone, WoundSeverity Before, ZoneDamageState After)? armDropHit)
        {
            HealthSnapshot snapshot = HealthSimulation.BuildSnapshot(_pools, _zones, _organs, _shock, _snapshot.Value.State);
            snapshot = HealthSimulation.ApplyUnsteady(snapshot, Time.time < _unsteadyUntil);
            snapshot.Environment = EnvironmentCoupling.Current;
            bool lostArmControl = _snapshot.Value.CanUseArms && !snapshot.CanUseArms;
            int dropArms = HealthSimulation.HeldItemDropMask(_snapshot.Value, snapshot, armDropHit);

            _snapshot.Value = snapshot;
            _debugDetail.Value = HealthDebugDetail.FromStates(_zones, _organs);

            HealthBodyPresentation.DropHeldItems(this, lostArmControl, dropArms);

            // Do not rely on SyncVar OnChange for this — FishNet may not invoke it on the
            // server when assigning the snapshot, which left unconscious players walking.
            if (!_deathTriggered)
            {
                Presentation.Apply(snapshot);
            }

            // Same host gap for local screen overlays and HUD alert consumers.
            _localFeedback.ApplyScreenEffectsFromSnapshot(_entity, snapshot);
            _vocalAudio.OnSnapshot(Transform.position, snapshot);
            SnapshotChanged?.Invoke(snapshot);
        }

        private void SyncSnapshot(HealthSnapshot oldValue, HealthSnapshot newValue, bool asServer)
        {
            _woundVfx?.ApplySnapshot(newValue);
            ApplySeveranceVisualsFromSnapshot(newValue);
            _localFeedback.ApplyScreenEffectsFromSnapshot(_entity, newValue);
            SnapshotChanged?.Invoke(newValue);
        }

        [TargetRpc(RunLocally = true)]
        private void RpcHitFlash(NetworkConnection target, float viewKick)
        {
            // Belt-and-suspenders: only flash while this body still has a local living mind.
            if (!HealthLocalFeedback.IsLocalOwnerMind(_entity) || _deathTriggered || _snapshot.Value.State == HealthState.Dead)
            {
                return;
            }

            HealthLocalFeedback.PlayHitFlash(viewKick);
        }

        /// <summary>Server: a body that stood up from a timed knockdown goes straight back to what health says.</summary>
        private void HandleKnockdownChanged(bool knockedDown)
        {
            if (!knockedDown && IsServerInitialized && !_deathTriggered)
            {
                Presentation.Apply(_snapshot.Value);
            }
        }

        private void ApplySeveranceVisualsFromSnapshot(HealthSnapshot snapshot)
        {
            if (_anatomy == null)
            {
                return;
            }

            for (int i = 0; i < HealthConstants.ZoneCount; i++)
            {
                if (snapshot.IsZoneSevered((BodyZone)i))
                {
                    _anatomy.ApplyVisualSeverance((BodyZone)i);
                }
            }
        }

        [Client]
        private void HandleMindChangedForLocalFeedback(Mind mind)
        {
            if (mind == null || !mind.IsOwner)
            {
                _localFeedback.ClearScreenEffectsIfDriving();
                return;
            }

            _localFeedback.ApplyScreenEffectsFromSnapshot(_entity, _snapshot.Value);
        }

        [Client]
        private void InitialAssignLocalFeedback()
        {
            if (_entity.Mind != null && _entity.Mind.IsOwner)
            {
                HandleMindChangedForLocalFeedback(_entity.Mind);
            }
        }

        [Server]
        private void EnsureBuiltinOrgans()
        {
            AttachOrganIfMissing("HumanBrain", OrganType.Brain);
            AttachOrganIfMissing("HumanHeart", OrganType.Heart);
            AttachOrganIfMissing("HumanLungLeft", OrganType.LeftLung);
            AttachOrganIfMissing("HumanLungRight", OrganType.RightLung);
            AttachOrganIfMissing("HumanLiver", OrganType.Liver);
        }

        [Server]
        private void AttachOrganIfMissing(string objectName, OrganType type)
        {
            Transform[] transforms = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name != objectName)
                {
                    continue;
                }

                OrganInstance organ = transforms[i].GetComponent<OrganInstance>();
                if (organ == null)
                {
                    organ = transforms[i].gameObject.AddComponent<OrganInstance>();
                }

                organ.Configure(type);
                return;
            }
        }
    }
}
