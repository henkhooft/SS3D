using SS3D.Core;
using SS3D.Systems.Atmospherics;
using SS3D.Systems.Atmospherics.Jobs;
using SS3D.Systems.Atmospherics.Pipes;
using SS3D.Systems.Combat;
using SS3D.Systems.Entities;
using SS3D.Systems.Entities.Humanoid.Body;
using SS3D.Systems.Inventory.Containers;
using SS3D.Systems.Inventory.Items;
using SS3D.Systems.Tile;
using System.Collections.Generic;
using UnityEngine;

namespace SS3D.Systems.Health
{
    /// <summary>
    /// Server: couples one <see cref="HumanHealthController"/> to the air around it on the 1 Hz health tick. Owns the
    /// body's current <see cref="HealthEnvironmentState"/>: samples the tile under the body, applies the worn seal and
    /// internals, then the turf's harm (burn on every zone, pressure on the lungs) and the O₂→CO₂ breath exchange, and
    /// finally runs <see cref="HumanHealthController.TickHealth"/>. The controller delegates its environment tick here.
    /// </summary>
    internal sealed class HealthEnvironmentCoupling
    {
        private readonly HumanHealthController _host;
        private readonly ZoneDamageState[] _zones;
        private readonly List<OrganState> _organs;

        public HealthEnvironmentCoupling(HumanHealthController host, ZoneDamageState[] zones, List<OrganState> organs)
        {
            _host = host;
            _zones = zones;
            _organs = organs;
        }

        /// <summary>What the body last read of its surroundings, after seal and internals; the snapshot carries it.</summary>
        public HealthEnvironmentState Current { get; private set; } = HealthEnvironmentState.SafeDefault;

        /// <summary>One health tick from the turf: samples, harms and breathes, then ticks the body's health.</summary>
        public void TickHealthFromEnvironment(HumanInventory inventory, EvaGearController evaGear)
        {
            if (HealthEnvironmentSettings.AtmosphericDamageDisabled)
            {
                Current = HealthEnvironmentState.SafeDefault;
                _host.TickHealth(atmosphereO2: 1f, toxinIntake: HealthConstants.BaseToxinIntake);
                return;
            }

            // Invincibility stops the harm, not the reading: its owner still sees what the air is doing.
            if (EntityInvincibility.IsInvincible(_host))
            {
                Current = ApplyInternals(ApplyWornSeal(SampleEnvironmentAtBody(), inventory), evaGear);
                _host.TickHealth(atmosphereO2: 1f, toxinIntake: HealthConstants.BaseToxinIntake);
                return;
            }

            Current = ApplyInternals(ApplyWornSeal(SampleEnvironmentAtBody(), inventory), evaGear);
            ApplyEnvironmentalExposure(Current);
            ApplyBreathExchange(Current);

            float toxinIntake = HealthEnvironmentExposure.ToxinIntakeFromPlasma(
                Current.PlasmaMoleFraction);
            _host.TickHealth(Current.AtmosphereBreathability, toxinIntake);
        }

        /// <summary>
        /// Suit and helmet seal together; a missing or breached piece breaks the whole seal (armor.md §3).
        /// </summary>
        private static HealthEnvironmentState ApplyWornSeal(HealthEnvironmentState env, HumanInventory inventory)
        {
            SealedGearItemExtension suit = FindWornSeal(inventory, ContainerType.ExoSuit);
            SealedGearItemExtension helmet = FindWornSeal(inventory, ContainerType.Head);

            env.IsBreached = (suit != null && suit.IsBreached) || (helmet != null && helmet.IsBreached);
            if (suit != null && helmet != null && !env.IsBreached)
            {
                env.IsSealed = true;
                env.HeatProtection = Mathf.Min(suit.HeatProtection, helmet.HeatProtection);
            }

            return env;
        }

        /// <summary>
        /// While internals are on, the breath comes from the tank and is drawn from it (armor.md §3).
        /// </summary>
        private HealthEnvironmentState ApplyInternals(HealthEnvironmentState env, EvaGearController evaGear)
        {
            GasTankItemExtension tank = evaGear != null ? evaGear.ServerBreathingTank() : null;
            if (tank == null)
            {
                return env;
            }

            GasTankMix breathed = tank.Contents;
            tank.ServerDraw(HealthEnvironmentExposure.BreathOxygenMoles(1f, LungFunction01()));
            return HealthEnvironmentExposure.BreatheFromTank(env, breathed, tank.Fill);
        }

        private float LungFunction01()
        {
            return HealthSimulation.StoredLungFunction01(_organs);
        }

        private static SealedGearItemExtension FindWornSeal(HumanInventory inventory, ContainerType slot)
        {
            if (inventory == null)
            {
                return null;
            }

            // TryGetTypeContainer, not Containers: that copies the list, and this runs for every body every tick.
            for (int i = 0; inventory.TryGetTypeContainer(slot, i, out AttachedContainer container); i++)
            {
                foreach (Item item in container.Items)
                {
                    if (item.TryGetComponent(out SealedGearItemExtension seal))
                    {
                        return seal;
                    }
                }
            }

            return null;
        }

        private HealthEnvironmentState SampleEnvironmentAtBody()
        {
            if (!SubSystems.TryGet(out TileSubSystem tiles)
                || tiles.CurrentMap == null
                || !SubSystems.TryGet(out AtmosSubSystem atmos)
                || atmos.Simulation == null)
            {
                return HealthEnvironmentState.SafeDefault;
            }

            TileCoord coord = tiles.QueryService.WorldToTile(_host.Transform.position, tiles.CurrentMap.MapId);
            AtmosSimulation simulation = atmos.Simulation;

            HumanoidSupportState support = HumanoidSpaceSupport.GetSupportAt(_host.Transform.position);
            if (support == HumanoidSupportState.Unknown)
            {
                // Map/AOI not ready — same spirit as missing Tile/Atmos above.
                return HealthEnvironmentState.SafeDefault;
            }

            // Off the atmos grid (past chunk extents) or no plenum: open space stays vacuum.
            if (support == HumanoidSupportState.Unsupported)
            {
                if (simulation.TryGetCellDebugInfo(coord, out AtmosCellDebugInfo vacuumInfo))
                {
                    return HealthEnvironmentExposure.FromVacuumCell(
                        vacuumInfo.Temperature,
                        vacuumInfo.BurnIntensity);
                }

                return HealthEnvironmentExposure.FromVacuumCell(
                    AtmosConstants.SpaceTemperature,
                    burnIntensity: 0f);
            }

            if (!simulation.TryGetCellDebugInfo(coord, out AtmosCellDebugInfo info))
            {
                // Floor present but atmos cell missing (init gap) — do not treat as space.
                return HealthEnvironmentState.SafeDefault;
            }

            if (info.State == AtmosCellState.Vacuum)
            {
                return HealthEnvironmentExposure.FromVacuumCell(info.Temperature, info.BurnIntensity);
            }

            if (AtmosAreaSampler.TrySampleTile(coord, simulation, out AtmosAreaSample sample))
            {
                return HealthEnvironmentExposure.FromTileSample(sample, isVacuum: false, info.BurnIntensity);
            }

            // Empty / zero-mole cell that isn't flagged vacuum yet — treat as unbreathable.
            return HealthEnvironmentExposure.FromVacuumCell(info.Temperature, info.BurnIntensity);
        }

        private void ApplyEnvironmentalExposure(HealthEnvironmentState env)
        {
            // Heat / cold / fire: surface burn across the whole body (slow per zone).
            float burn = HealthEnvironmentExposure.EnvironmentalBurnDamage(
                env.TemperatureKelvin,
                env.BurnIntensity,
                env.IsSealed,
                env.HeatProtection);
            if (burn > 0f)
            {
                for (int zone = 0; zone < _zones.Length; zone++)
                {
                    ApplyEnvironmentalZoneBurn((BodyZone)zone, burn);
                }
            }

            // Pressure extremes: lung barotrauma — not chest burn.
            float lungDamage = HealthEnvironmentExposure.PressureLungDamage(
                env.PressureKpa,
                env.IsVacuum,
                env.IsSealed);
            if (lungDamage > 0f)
            {
                OrganSimulation.ApplyLungDamage(_organs, lungDamage);
            }
        }

        private void ApplyEnvironmentalZoneBurn(BodyZone zone, float burn)
        {
            int index = (int)zone;
            if (index < 0 || index >= _zones.Length || burn <= 0f)
            {
                return;
            }

            ZoneDamageState state = _zones[index];
            if (state.IsSevered)
            {
                return;
            }

            state.Burn += burn;
            HealthSimulation.RefreshZoneDerivedState(ref state, zone);
            HealthSimulation.RefreshBleeding(ref state, zone);

            _zones[index] = state;
            // Temp/fire burn is dermal — do not cascade chest burn into heart/lung organ
            // damage here; pressure owns lung trauma via ApplyLungDamage.
        }

        private void ApplyBreathExchange(HealthEnvironmentState env)
        {
            // Internals breathe from the tank and exhale nothing into the room, so atmos cells stay asleep.
            if (!env.HasSample || env.IsVacuum || env.OnInternals || env.AtmosphereBreathability <= 0f)
            {
                return;
            }

            if (!SubSystems.TryGet(out TileSubSystem tiles)
                || tiles.CurrentMap == null
                || !SubSystems.TryGet(out AtmosSubSystem atmos)
                || atmos.Simulation == null)
            {
                return;
            }

            float request = HealthEnvironmentExposure.BreathOxygenMoles(
                env.AtmosphereBreathability,
                LungFunction01());
            if (request <= 0f)
            {
                return;
            }

            TileCoord coord = tiles.QueryService.WorldToTile(_host.Transform.position, tiles.CurrentMap.MapId);
            AtmosSimulation simulation = atmos.Simulation;
            if (!simulation.TryRemoveMoles(
                    coord,
                    AtmosConstants.Oxygen,
                    request,
                    out float removed,
                    out float sourceTemperature)
                || removed <= 0f)
            {
                return;
            }

            simulation.TryAddMolesAtTemperature(
                coord,
                AtmosConstants.CarbonDioxide,
                removed,
                sourceTemperature);
        }
    }
}
