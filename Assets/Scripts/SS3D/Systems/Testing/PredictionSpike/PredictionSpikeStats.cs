using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FishNet;
using FishNet.Managing;
using FishNet.Managing.Statistic;
using UnityEngine;

namespace SS3D.Systems.Testing.PredictionSpike
{
    /// <summary>
    /// Measures the Phase 4 spike (<see cref="PredictedWalkerSpike"/>). On the owner: each reconcile, how far the walker's
    /// present moved between before the reconcile and after the replay (the correction a player would see without
    /// smoothing). On the server: the time each ticked step takes, and the server's traffic. One window at a time:
    /// <see cref="Begin"/>, then <see cref="Report"/>.
    /// </summary>
    public static class PredictionSpikeStats
    {
        /// <summary>A correction under this is noise, not one a player could see (metres).</summary>
        public const float VisibleMetres = 0.01f;

        private static readonly List<PredictedWalkerSpike> Walkers = new();
        private static readonly Dictionary<PredictedWalkerSpike, Vector3> BeforeReconcile = new();
        private static readonly List<float> Corrections = new();
        private static NetworkManager Subscribed;
        private static FishNet.Managing.Predicting.PredictionManager PredictionSubscribed;
        private static NetworkTrafficStatistics Traffic;
        private static int Reconciles;
        private static long ReconcileStarted;
        private static long ReconcileTicks;
        private static long ReconcileWorstTicks;
        private static long ServerStepTicks;
        private static int ServerSteps;
        private static ulong BytesIn;
        private static ulong BytesOut;
        private static float WindowStarted;
        private static uint TickStarted;

        public static IReadOnlyList<PredictedWalkerSpike> All => Walkers;

        /// <summary>Owner reconciles measured in this window (the feel HUD reads these live).</summary>
        public static int ReconcileCount => Reconciles;

        public static int VisibleCount { get; private set; }

        public static int LargeCount { get; private set; }

        /// <summary>The latest correction that moved the walker at least <see cref="VisibleMetres"/> (metres).</summary>
        public static float LastVisible { get; private set; }

        public static float WorstCorrection { get; private set; }

        /// <summary>When the latest visible correction happened (<see cref="Time.realtimeSinceStartup"/>), or -1.</summary>
        public static float LastVisibleAt { get; private set; } = -1f;

        /// <summary>FishNet's simulated one-way latency on this peer (ms).</summary>
        public static int OneWayMs { get; private set; }

        public static void Register(PredictedWalkerSpike walker)
        {
            if (!Walkers.Contains(walker))
            {
                Walkers.Add(walker);
            }

            Subscribe(InstanceFinder.NetworkManager);
            if (PredictionSubscribed != walker.PredictionManager && walker.PredictionManager != null)
            {
                PredictionSubscribed = walker.PredictionManager;
                walker.PredictionManager.OnPreReconcile += (_, _) => Capture();
                walker.PredictionManager.OnPostReconcile += (_, _) => Measure();
            }
        }

        public static void Unregister(PredictedWalkerSpike walker)
        {
            Walkers.Remove(walker);
            BeforeReconcile.Remove(walker);
        }

        /// <summary>Starts a measuring window: everything counted so far is dropped.</summary>
        public static void Begin()
        {
            Subscribe(InstanceFinder.NetworkManager);
            Corrections.Clear();
            Reconciles = 0;
            VisibleCount = 0;
            LargeCount = 0;
            LastVisible = 0f;
            WorstCorrection = 0f;
            LastVisibleAt = -1f;
            ReconcileTicks = 0;
            ReconcileWorstTicks = 0;
            ServerStepTicks = 0;
            ServerSteps = 0;
            BytesIn = 0;
            BytesOut = 0;
            WindowStarted = Time.realtimeSinceStartup;
            TickStarted = InstanceFinder.TimeManager != null ? InstanceFinder.TimeManager.LocalTick : 0;
        }

        /// <summary>Delays everything this peer sends by <paramref name="oneWayMs"/> (FishNet's latency simulator).</summary>
        public static void SetLatency(int oneWayMs, float packetLoss = 0f)
        {
            FishNet.Managing.Transporting.LatencySimulator simulator = InstanceFinder.TransportManager.LatencySimulator;
            OneWayMs = oneWayMs;
            simulator.SetLatency(oneWayMs);
            simulator.SetPacketLoss(packetLoss);
            simulator.SetEnabled(oneWayMs > 0 || packetLoss > 0f);
        }

        public static void AddServerStep(long stopwatchTicks)
        {
            ServerStepTicks += stopwatchTicks;
            ServerSteps++;
        }

        /// <summary>The window so far, as one line.</summary>
        public static string Report(string label)
        {
            float seconds = Mathf.Max(0.001f, Time.realtimeSinceStartup - WindowStarted);
            uint ticks = InstanceFinder.TimeManager != null ? InstanceFinder.TimeManager.LocalTick - TickStarted : 0;
            string line = $"[prediction-spike] {label}: {seconds:F1} s, {ticks} ticks, {Walkers.Count} walkers";
            if (Reconciles > 0)
            {
                List<float> sorted = Corrections.OrderBy(c => c).ToList();
                int visible = sorted.Count(c => c >= VisibleMetres);
                int large = sorted.Count(c => c >= 0.05f);
                float p95 = sorted.Count > 0 ? sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * 0.95f))] : 0f;
                line += $"; owner: {Reconciles} reconciles, {visible} moved it ≥1 cm ({100f * visible / Reconciles:F1} %), "
                    + $"{large} ≥5 cm, worst {sorted.LastOrDefault() * 100f:F1} cm, p95 {p95 * 100f:F2} cm, "
                    + $"mean {(sorted.Count > 0 ? sorted.Average() * 100f : 0f):F2} cm, "
                    + $"reconcile+replay {ReconcileTicks * 1000.0 / Stopwatch.Frequency / Reconciles:F3} ms mean, "
                    + $"{ReconcileWorstTicks * 1000.0 / Stopwatch.Frequency:F2} ms worst";
            }

            if (ServerSteps > 0)
            {
                double microseconds = ServerStepTicks * 1e6 / Stopwatch.Frequency;
                line += $"; server: {ServerSteps} steps, {microseconds / ServerSteps:F1} µs a step, "
                    + $"{microseconds / Mathf.Max(1, ticks) / 1000.0:F3} ms a tick for all walkers, "
                    + $"traffic in {BytesIn / seconds:F0} B/s, out {BytesOut / seconds:F0} B/s";
            }

            return line;
        }

        private static void Subscribe(NetworkManager networkManager)
        {
            if (networkManager == null || networkManager == Subscribed)
            {
                return;
            }

            Subscribed = networkManager;
            if (networkManager.StatisticsManager != null && networkManager.StatisticsManager.TryGetNetworkTrafficStatistics(out Traffic))
            {
                Traffic.SetUpdateServer(true);
                Traffic.OnNetworkTraffic += (_, server, _) =>
                {
                    BytesIn += server.InboundBytes;
                    BytesOut += server.OutboundBytes;
                };
            }
        }

        private static void Capture()
        {
            ReconcileStarted = Stopwatch.GetTimestamp();
            BeforeReconcile.Clear();
            foreach (PredictedWalkerSpike walker in Walkers)
            {
                if (walker != null && walker.IsOwner && !walker.IsServerInitialized)
                {
                    BeforeReconcile[walker] = walker.Position;
                }
            }
        }

        private static void Measure()
        {
            long took = Stopwatch.GetTimestamp() - ReconcileStarted;
            if (BeforeReconcile.Count > 0)
            {
                ReconcileTicks += took;
                ReconcileWorstTicks = System.Math.Max(ReconcileWorstTicks, took);
            }

            foreach (KeyValuePair<PredictedWalkerSpike, Vector3> before in BeforeReconcile)
            {
                if (before.Key != null)
                {
                    Reconciles++;
                    float correction = Vector3.Distance(before.Value, before.Key.Position);
                    Corrections.Add(correction);
                    WorstCorrection = Mathf.Max(WorstCorrection, correction);
                    if (correction >= VisibleMetres)
                    {
                        VisibleCount++;
                        LastVisible = correction;
                        LastVisibleAt = Time.realtimeSinceStartup;
                    }

                    if (correction >= 0.05f)
                    {
                        LargeCount++;
                    }
                }
            }

            BeforeReconcile.Clear();
        }
    }
}
