using Unity.Collections;
using UnityEngine;

namespace SS3D.Systems.Atmospherics
{
    /// <summary>
    /// Allocation of <see cref="AtmosSimulation"/>'s persistent native buffers: the per-gas specific
    /// heat and molar mass tables, and growing a per-cell buffer when a chunk is added. The simulation
    /// owns and disposes every buffer; it delegates building and resizing them here.
    /// </summary>
    internal static class AtmosNativeBuffers
    {
        internal static NativeArray<float> BuildSpecificHeats(float[] overrides)
        {
            var heats = new NativeArray<float>(AtmosConstants.MaxGasTypes, Allocator.Persistent);

            // Core gas defaults first, so an unassigned registry still has sane thermodynamics.
            foreach (GasDefault gas in GasDefaults.Core)
            {
                if (gas.Id < AtmosConstants.MaxGasTypes)
                    heats[gas.Id] = gas.SpecificHeat;
            }

            if (overrides != null)
            {
                int count = Mathf.Min(overrides.Length, AtmosConstants.MaxGasTypes);
                for (int i = 0; i < count; i++)
                {
                    if (overrides[i] > 0f)
                        heats[i] = overrides[i];
                }
            }

            return heats;
        }

        internal static NativeArray<float> BuildMolarMasses(float[] overrides)
        {
            var masses = new NativeArray<float>(AtmosConstants.MaxGasTypes, Allocator.Persistent);

            foreach (GasDefault gas in GasDefaults.Core)
            {
                if (gas.Id < AtmosConstants.MaxGasTypes)
                    masses[gas.Id] = gas.MolarMass;
            }

            if (overrides != null)
            {
                int count = Mathf.Min(overrides.Length, AtmosConstants.MaxGasTypes);
                for (int i = 0; i < count; i++)
                {
                    if (overrides[i] > 0f)
                        masses[i] = overrides[i];
                }
            }

            return masses;
        }

        internal static void ResizeNativeArray<T>(ref NativeArray<T> array, int length) where T : struct
        {
            if (length <= 0)
            {
                if (array.IsCreated)
                    array.Dispose();
                array = default;
                return;
            }

            var resized = new NativeArray<T>(length, Allocator.Persistent);

            if (array.IsCreated)
            {
                // Preserve already-initialised cells; growing must not wipe existing chunks.
                int copyLength = Mathf.Min(array.Length, length);
                NativeArray<T>.Copy(array, resized, copyLength);
                array.Dispose();
            }

            array = resized;
        }
    }
}
