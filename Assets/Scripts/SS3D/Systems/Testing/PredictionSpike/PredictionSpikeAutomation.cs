using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FishNet;
using FishNet.Connection;
using SS3D.Core;
using SS3D.Systems.Entities;
using UnityEngine;

namespace SS3D.Systems.Testing.PredictionSpike
{
    /// <summary>
    /// mppm:prediction-spike (body network state Phase 4, Decision 15). Every peer builds the same bare test floor far from
    /// the station (<c>spike_floor</c>). The host runs one window per latency (<c>spike_window</c>): it sets the latency on
    /// both sides, spawns a walker for the client and <c>bots</c> unowned walkers, measures the server, and waits for the
    /// client's numbers. The client walks a fixed path each time it gets a walker (<c>spike_drive</c>). Spike code: not
    /// for develop.
    /// </summary>
    public static class PredictionSpikeAutomation
    {
        public const string PrefabPath = "Assets/Content/Testing/PredictionSpike/PredictedWalkerSpike.prefab";

        /// <summary>The test floor's centre: far from any station.</summary>
        public static readonly Vector3 Origin = new(1000f, 0f, 1000f);

        /// <summary>The owner's path: intent (world), run, seconds. Walk, run, turn, stop, reverse, then run into a wall.</summary>
        private static readonly (Vector3 Intent, bool Run, float Seconds)[] Path =
        {
            (Vector3.right, false, 3f),
            (Vector3.right, true, 3f),
            (Vector3.forward, true, 2f),
            (Vector3.zero, false, 1.5f),
            (Vector3.left, false, 2f),
            (Vector3.forward, true, 3f),
            (Vector3.zero, false, 1.5f),
        };

        private static readonly List<GameObject> Floor = new();

        public static bool Handles(string opcode) => opcode is "spike_floor" or "spike_window" or "spike_drive" or "spike_feel" or "spike_feel_drive";

        public static IEnumerator Run(string opcode, string[] args, float timeoutSeconds) => opcode switch
        {
            "spike_floor" => BuildFloor(),
            "spike_window" => Window(args[0], int.Parse(args[1]), int.Parse(args[2]), args.Length > 3 ? args[3] : "none", timeoutSeconds),
            "spike_drive" => Drive(int.Parse(args[0]), timeoutSeconds),
            "spike_feel" => Feel(int.Parse(args[0]), args.Length > 1 && args[1] == "bots"),
            "spike_feel_drive" => FeelDrive(),
            _ => throw new InvalidOperationException($"PredictionSpikeAutomation has no step {opcode}"),
        };

        /// <summary>A floor, and a wall across the end of the owner's path; static colliders, the same on every peer.</summary>
        private static IEnumerator BuildFloor()
        {
            if (Floor.Count == 0)
            {
                Floor.Add(Box("SpikeFloor", Origin + new Vector3(0f, -0.5f, 0f), new Vector3(80f, 1f, 80f)));
                Floor.Add(Box("SpikeWall", Origin + new Vector3(13.5f, 1f, 12f), new Vector3(8f, 2f, 0.5f)));
            }

            yield break;
        }

        private static GameObject Box(string name, Vector3 centre, Vector3 size)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.position = centre;
            box.transform.localScale = size;
            return box;
        }

        /// <summary>
        /// Host: one measured window at <paramref name="oneWayMs"/> each way with <paramref name="bots"/> bots.
        /// <paramref name="mode"/>: <c>none</c>; <c>nudge</c>, the server alone shoves the owner's walker once mid-path (the
        /// owner must see it corrected); <c>cheat</c>, the owner steps 1.5 times as fast as the server allows; <c>contact</c>,
        /// one bot stands in the owner's path and one sweeps across it; <c>loss</c>, 2 % of packets each way are dropped.
        /// </summary>
        private static IEnumerator Window(string label, int oneWayMs, int bots, string mode, float timeoutSeconds)
        {
            GameObject prefab = LoadPrefab();
            NetworkConnection client = InstanceFinder.ServerManager.Clients.Values.FirstOrDefault(c => !c.IsLocalClient);
            if (client == null)
            {
                throw new InvalidOperationException("spike_window: no remote client");
            }

            float loss = mode == "loss" ? 0.02f : 0f;
            PredictionSpikeStats.SetLatency(oneWayMs, loss);
            PredictedWalkerSpike.LastOwnerReport = null;
            List<GameObject> spawned = new();
            for (int i = 0; i < bots; i++)
            {
                Vector3 at = i == 0
                    ? Origin + new Vector3(10f, 0.05f, -3f)
                    : Origin + new Vector3(-10f - 3f * (i % 6), 0.05f, -10f - 3f * (i / 6));
                GameObject bot = UnityEngine.Object.Instantiate(prefab, at, Quaternion.identity);
                bot.GetComponent<PredictedWalkerSpike>().BotIndex = i;
                InstanceFinder.ServerManager.Spawn(bot);
                spawned.Add(bot);
            }

            if (mode == "contact")
            {
                // On the owner's run line (z 0): one standing at x 7 just off centre (the owner walks into it), one sweeping across x 12.
                spawned.Add(SpawnBot(prefab, Origin + new Vector3(7f, 0.05f, 0.1f), PredictedWalkerSpike.StandingBot));
                spawned.Add(SpawnBot(prefab, Origin + new Vector3(12f, 0.05f, 0f), PredictedWalkerSpike.SweepingBot));
            }

            GameObject walker = UnityEngine.Object.Instantiate(prefab, Origin + new Vector3(0f, 0.05f, 0f), Quaternion.identity);
            InstanceFinder.ServerManager.Spawn(walker, client);
            spawned.Add(walker);
            yield return new WaitForSeconds(0.5f);
            PredictedWalkerSpike walking = walker.GetComponent<PredictedWalkerSpike>();
            walking.TargetSetup(client, oneWayMs, loss, mode == "cheat" ? 1.5f : 1f);
            PredictionSpikeStats.Begin();
            if (mode == "nudge")
            {
                yield return new WaitForSeconds(6f);
                walking.PendingServerNudge = 0.35f;
            }

            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (PredictedWalkerSpike.LastOwnerReport == null)
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    throw new TimeoutException($"spike_window {label}: the client never reported");
                }

                yield return null;
            }

            string server = PredictionSpikeStats.Report($"{label} server ({bots} bots, {oneWayMs} ms each way)");
            Debug.Log(server);
            Debug.Log($"[prediction-spike] {label} owner says: {PredictedWalkerSpike.LastOwnerReport}");
            foreach (GameObject gone in spawned)
            {
                InstanceFinder.ServerManager.Despawn(gone);
            }

            PredictionSpikeStats.SetLatency(0);
            yield return new WaitForSeconds(1f);
        }

        /// <summary>Client: <paramref name="windows"/> times, waits for its walker, walks the path, and reports.</summary>
        private static IEnumerator Drive(int windows, float timeoutSeconds)
        {
            for (int window = 0; window < windows; window++)
            {
                PredictedWalkerSpike walker = null;
                float deadline = Time.realtimeSinceStartup + timeoutSeconds;
                while (walker == null)
                {
                    if (Time.realtimeSinceStartup > deadline)
                    {
                        throw new TimeoutException($"spike_drive: no walker for window {window + 1}");
                    }

                    walker = PredictionSpikeStats.All.FirstOrDefault(w => w != null && w.IsOwner && w.IsSpawned);
                    yield return null;
                }

                // Let the latency settle and FishNet's tick estimate catch up before measuring.
                yield return new WaitForSeconds(1.5f);
                PredictionSpikeStats.Begin();
                Vector3 start = walker.Position;
                float walked = 0f;
                float closest = float.MaxValue;
                Vector3 last = start;
                foreach ((Vector3 intent, bool run, float seconds) in Path)
                {
                    walker.ScriptedIntent = intent;
                    walker.ScriptedRun = run;
                    float until = Time.time + seconds;
                    while (Time.time < until)
                    {
                        walked += Vector3.Distance(last, walker.Position);
                        last = walker.Position;
                        foreach (PredictedWalkerSpike other in PredictionSpikeStats.All)
                        {
                            if (other != null && other != walker)
                            {
                                closest = Mathf.Min(closest, Vector3.Distance(other.transform.position, walker.Position));
                            }
                        }

                        yield return null;
                    }
                }

                walker.ScriptedIntent = Vector3.zero;
                string report = PredictionSpikeStats.Report($"window {window + 1} owner")
                    + $"; rtt {InstanceFinder.TimeManager.RoundTripTime} ms, walked {walked:F1} m, ended {Vector3.Distance(start, walker.Position):F1} m from start"
                    + (closest < float.MaxValue ? $", closest other walker {closest:F2} m" : string.Empty);
                Debug.Log(report);
                walker.CmdReport(report);
                while (walker != null && walker.IsSpawned)
                {
                    yield return null;
                }

                PredictionSpikeStats.SetLatency(0);
            }
        }

        /// <summary>
        /// Host, feel test: spawns the client's walker beside its body on the station (and, with <paramref name="bots"/>,
        /// one bot standing ahead and one pacing beside it), starts at <paramref name="oneWayMs"/> each way, and holds
        /// until the client leaves. The client picks the latency from then on.
        /// </summary>
        private static IEnumerator Feel(int oneWayMs, bool bots)
        {
            GameObject prefab = LoadPrefab();
            // The client embarks on its own, as slowly as its clone loads: wait for any remote client's body. Re-read the
            // connections each frame; the one present first can be a stale attempt that goes away.
            NetworkConnection client = null;
            Transform body = null;
            EntitySubSystem entities = SubSystems.Get<EntitySubSystem>();
            while (body == null)
            {
                foreach (NetworkConnection candidate in InstanceFinder.ServerManager.Clients.Values)
                {
                    if (!candidate.IsLocalClient && candidate.IsActive && entities.TryGetSpawnedEntity(candidate, out Entity entity))
                    {
                        client = candidate;
                        body = entity.transform;
                        break;
                    }
                }

                yield return null;
            }

            Vector3 at = body.position + body.forward * 1.5f + Vector3.up * 0.05f;
            List<GameObject> spawned = new();
            if (bots)
            {
                spawned.Add(SpawnBot(prefab, at + body.forward * 3f, PredictedWalkerSpike.StandingBot));
                spawned.Add(SpawnBot(prefab, at + body.right * 2f, PredictedWalkerSpike.SweepingBot));
            }

            GameObject walker = UnityEngine.Object.Instantiate(prefab, at, Quaternion.identity);
            InstanceFinder.ServerManager.Spawn(walker, client);
            spawned.Add(walker);
            PredictionSpikeStats.SetLatency(oneWayMs);
            yield return new WaitForSeconds(0.5f);
            walker.GetComponent<PredictedWalkerSpike>().TargetSetup(client, oneWayMs, 0f, 1f);
            Debug.Log($"[prediction-spike] feel test: walker spawned for client {client.ClientId} at {oneWayMs} ms each way");
            while (client.IsActive)
            {
                yield return null;
            }

            foreach (GameObject gone in spawned.Where(g => g != null))
            {
                InstanceFinder.ServerManager.Despawn(gone);
            }

            PredictionSpikeStats.SetLatency(0);
        }

        /// <summary>Client, feel test: hands the keyboard and camera to its walker, then holds until the walker goes.</summary>
        private static IEnumerator FeelDrive()
        {
            PredictedWalkerSpike walker = null;
            while (walker == null)
            {
                walker = PredictionSpikeStats.All.FirstOrDefault(w => w != null && w.IsOwner && w.IsSpawned);
                yield return null;
            }

            // TargetSetup sets this peer's latency; give it a moment so the driver starts from the host's pick.
            yield return new WaitForSeconds(1f);
            PredictionFeelDriver.Attach(walker, PredictionSpikeStats.OneWayMs);
            while (walker != null && walker.IsSpawned)
            {
                yield return null;
            }
        }

        private static GameObject SpawnBot(GameObject prefab, Vector3 at, int pattern)
        {
            GameObject bot = UnityEngine.Object.Instantiate(prefab, at, Quaternion.identity);
            bot.GetComponent<PredictedWalkerSpike>().BotIndex = pattern;
            InstanceFinder.ServerManager.Spawn(bot);
            return bot;
        }

        private static GameObject LoadPrefab()
        {
#if UNITY_EDITOR
            GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab != null)
            {
                return prefab;
            }
#endif
            throw new InvalidOperationException($"spike_window: no prefab at {PrefabPath} (editor only)");
        }
    }
}
