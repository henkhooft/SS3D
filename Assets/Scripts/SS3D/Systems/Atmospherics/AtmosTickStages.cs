using SS3D.Systems.Atmospherics.Jobs;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace SS3D.Systems.Atmospherics
{
    /// <summary>
    /// The managed stages of an <see cref="AtmosSimulation"/> tick around its jobs: rebuilding the
    /// active list and working set, choosing the edge-flow substep count, and the per-cell pressure
    /// math those need. Pure functions over the native buffers the simulation owns and passes by ref;
    /// the simulation delegates to them so its tick allocates nothing new.
    /// </summary>
    internal static class AtmosTickStages
    {
        internal static float GetCellMoles(ref NativeArray<float> molesRead, int gasTypeCount, int cellCount, int cellIndex)
        {
            if (cellIndex < 0 || cellIndex >= cellCount)
                return 0f;

            float totalMoles = 0f;
            int baseIndex = cellIndex * AtmosConstants.MaxGasTypes;
            for (int gasId = 0; gasId < gasTypeCount; gasId++)
                totalMoles += molesRead[baseIndex + gasId];

            return totalMoles;
        }

        internal static float GetPressure(ref NativeArray<float> molesRead, int gasTypeCount, int cellCount, int cellIndex, AtmosCellMeta meta)
        {
            if (meta.Volume <= 0f || meta.Temperature <= 0f)
                return 0f;

            return GetCellMoles(ref molesRead, gasTypeCount, cellCount, cellIndex) * AtmosFluxConstants.GasConstant * meta.Temperature / meta.Volume / 1000f;
        }

        internal static void RebuildActiveList(
            ref NativeList<int> activeCells,
            HashSet<int> pendingActivate,
            HashSet<int> setScratch,
            ref NativeArray<AtmosCellMeta> cellMeta,
            int cellCount)
        {
            setScratch.Clear();
            for (int i = 0; i < activeCells.Length; i++)
                setScratch.Add(activeCells[i]);

            foreach (int cellIndex in pendingActivate)
                setScratch.Add(cellIndex);

            pendingActivate.Clear();
            activeCells.Clear();

            foreach (int cellIndex in setScratch)
            {
                if (cellIndex < 0 || cellIndex >= cellCount)
                    continue;

                if (cellMeta[cellIndex].IsSimulated)
                    activeCells.Add(cellIndex);
            }
        }

        internal static void BuildWorkingSet(
            ref NativeList<int> activeCells,
            ref NativeList<int> workingSet,
            HashSet<int> setScratch,
            ref NativeArray<AtmosNeighbours> neighbours,
            int cellCount)
        {
            setScratch.Clear();
            workingSet.Clear();

            for (int i = 0; i < activeCells.Length; i++)
            {
                int cellIndex = activeCells[i];
                if (setScratch.Add(cellIndex))
                    workingSet.Add(cellIndex);

                for (int direction = 0; direction < 4; direction++)
                {
                    int neighbourIndex = neighbours[cellIndex].Get(direction);
                    if (neighbourIndex < 0 || neighbourIndex >= cellCount)
                        continue;

                    if (setScratch.Add(neighbourIndex))
                        workingSet.Add(neighbourIndex);
                }
            }
        }

        internal static void RefreshActiveListFromWorkingSet(
            ref NativeList<int> activeCells,
            ref NativeList<int> workingSet,
            ref NativeArray<AtmosCellMeta> cellMeta,
            ref NativeArray<float> burnIntensity,
            int cellCount)
        {
            activeCells.Clear();
            for (int i = 0; i < workingSet.Length; i++)
            {
                int cellIndex = workingSet[i];
                if (cellIndex < 0 || cellIndex >= cellCount)
                    continue;

                if (cellMeta[cellIndex].IsSimulated)
                    activeCells.Add(cellIndex);
                else if (burnIntensity.IsCreated)
                    burnIntensity[cellIndex] = 0f;
            }
        }

        // Fixed count while anything is moving, so wave speed stays the same through a breach; a
        // calm station keeps the cost of a single substep.
        internal static int GetEdgeFlowSubsteps(
            ref NativeList<int> activeCells,
            ref NativeArray<float> molesRead,
            ref NativeArray<AtmosCellMeta> cellMeta,
            ref NativeArray<AtmosNeighbours> neighbours,
            ref NativeArray<AtmosEdgeFlow> edgeFlow,
            int gasTypeCount,
            int cellCount)
        {
            for (int i = 0; i < activeCells.Length; i++)
            {
                int cellIndex = activeCells[i];
                float selfPressure = GetPressure(ref molesRead, gasTypeCount, cellCount, cellIndex, cellMeta[cellIndex]);
                AtmosEdgeFlow selfFlow = edgeFlow[cellIndex];
                if (Mathf.Abs(selfFlow.North) > AtmosFluxConstants.EdgeFlowSubstepFlow ||
                    Mathf.Abs(selfFlow.East) > AtmosFluxConstants.EdgeFlowSubstepFlow)
                {
                    return AtmosFluxConstants.MaxBreachSubsteps;
                }

                for (int direction = 0; direction < 4; direction++)
                {
                    int neighbourIndex = neighbours[cellIndex].Get(direction);
                    if (neighbourIndex < 0 || cellMeta[neighbourIndex].State == AtmosCellState.Blocked)
                        continue;

                    float neighbourPressure = GetPressure(ref molesRead, gasTypeCount, cellCount, neighbourIndex, cellMeta[neighbourIndex]);
                    if (Mathf.Abs(selfPressure - neighbourPressure) > AtmosFluxConstants.EdgeFlowSubstepPressure)
                        return AtmosFluxConstants.MaxBreachSubsteps;

                    if (direction >= 2 &&
                        Mathf.Abs(edgeFlow[neighbourIndex].Get(direction - 2)) > AtmosFluxConstants.EdgeFlowSubstepFlow)
                    {
                        return AtmosFluxConstants.MaxBreachSubsteps;
                    }
                }
            }

            return 1;
        }

        internal static void ClearBurnIntensityActiveOnly(ref NativeList<int> activeCells, ref NativeArray<float> burnIntensity)
        {
            if (!burnIntensity.IsCreated)
                return;

            for (int i = 0; i < activeCells.Length; i++)
            {
                int cellIndex = activeCells[i];
                if (cellIndex >= 0 && cellIndex < burnIntensity.Length)
                    burnIntensity[cellIndex] = 0f;
            }
        }
    }
}
