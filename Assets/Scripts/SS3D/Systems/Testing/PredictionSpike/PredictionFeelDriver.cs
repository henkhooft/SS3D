using System;
using Coimbra;
using FishNet;
using SS3D.Core;
using SS3D.Systems.Inputs;
using SS3D.Systems.Screens;
using SS3D.Systems.Vision;
using UnityEngine;
using UnityEngine.InputSystem;
using Actor = SS3D.Core.Behaviours.Actor;

namespace SS3D.Systems.Testing.PredictionSpike
{
    /// <summary>
    /// The Phase 4 feel test (mppm:prediction-feel), on the client that owns a <see cref="PredictedWalkerSpike"/>:
    /// the game's movement keys drive the walker instead of the body (WASD relative to the camera, Caps Lock toggles
    /// run), the camera follows the walker, the field of view is off, and a panel shows the latency and every
    /// correction. <c>[</c> and <c>]</c> step the latency, <c>K</c> has the server shove the walker (what a correction
    /// looks like), <c>J</c> zeroes the counters. Spike code: not for develop.
    /// </summary>
    public sealed class PredictionFeelDriver : MonoBehaviour
    {
        /// <summary>One-way delays [ and ] step through: round trips of 0, 50, 100, 150, 250 and 400 ms.</summary>
        private static readonly int[] OneWayPresets = { 0, 25, 50, 75, 125, 200 };

        private PredictedWalkerSpike _walker;
        private Actor _camera;
        private IInputHandle _movementSuppressed;
        private VisionSubSystem _vision;
        private int _preset;
        private bool _running;
        private GUIStyle _style;

        /// <summary>Takes over the keyboard and camera for <paramref name="walker"/>, starting at <paramref name="oneWayMs"/>.</summary>
        public static PredictionFeelDriver Attach(PredictedWalkerSpike walker, int oneWayMs)
        {
            PredictionFeelDriver driver = new GameObject("PredictionFeelDriver").AddComponent<PredictionFeelDriver>();
            driver._walker = walker;
            driver._preset = Math.Max(0, Array.IndexOf(OneWayPresets, oneWayMs));
            return driver;
        }

        private void Start()
        {
            InputSubSystem inputs = SubSystems.Get<InputSubSystem>();
            _movementSuppressed = inputs.SuppressMap(inputs.Inputs.Movement.Get());
            if (SubSystems.TryGet(out _vision))
            {
                _vision.SetSuppressed(true);
            }

            if (SceneRegistry<CameraFollow>.Count > 0)
            {
                SceneRegistry<CameraFollow>.All[0].SetTarget(_walker.gameObject);
            }

            _camera = SubSystems.Get<CameraSubSystem>().PlayerCamera;
            ApplyLatency();
            PredictionSpikeStats.Begin();
            Debug.Log($"[prediction-spike] feel driver on the walker at {_walker.Position}, camera {(SceneRegistry<CameraFollow>.Count > 0 ? "following" : "missing")}");
        }

        private void OnDestroy()
        {
            _movementSuppressed?.Dispose();
            if (_vision != null)
            {
                _vision.SetSuppressed(false);
            }
        }

        private void Update()
        {
            if (_walker == null || !_walker.IsSpawned)
            {
                gameObject.Dispose(true);
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            Vector2 keys = Vector2.zero;
            keys.y += keyboard.wKey.isPressed ? 1f : 0f;
            keys.y -= keyboard.sKey.isPressed ? 1f : 0f;
            keys.x += keyboard.dKey.isPressed ? 1f : 0f;
            keys.x -= keyboard.aKey.isPressed ? 1f : 0f;
            if (keyboard.capsLockKey.wasPressedThisFrame)
            {
                _running = !_running;
            }

            if (keyboard.leftBracketKey.wasPressedThisFrame && _preset > 0)
            {
                _preset--;
                ApplyLatency();
            }

            if (keyboard.rightBracketKey.wasPressedThisFrame && _preset < OneWayPresets.Length - 1)
            {
                _preset++;
                ApplyLatency();
            }

            if (keyboard.kKey.wasPressedThisFrame)
            {
                _walker.CmdShove();
            }

            if (keyboard.jKey.wasPressedThisFrame)
            {
                PredictionSpikeStats.Begin();
            }

            // The body's own rule (HumanoidController.InputToWorld): forward is the camera's view on the floor.
            Vector3 forward = _camera != null ? Vector3.Cross(_camera.Right, Vector3.up).normalized : Vector3.forward;
            Vector3 right = _camera != null ? Vector3.Cross(Vector3.up, _camera.Forward).normalized : Vector3.right;
            _walker.ScriptedIntent = Vector3.ClampMagnitude(keys.y * forward + keys.x * right, 1f);
            _walker.ScriptedRun = _running;
        }

        private void ApplyLatency()
        {
            int oneWay = OneWayPresets[_preset];
            PredictionSpikeStats.SetLatency(oneWay);
            _walker.CmdSetLatency(oneWay);
            PredictionSpikeStats.Begin();
        }

        private void OnGUI()
        {
            _style ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 15, richText = true };
            int oneWay = OneWayPresets[_preset];
            long rtt = InstanceFinder.TimeManager != null ? InstanceFinder.TimeManager.RoundTripTime : 0;
            bool flash = PredictionSpikeStats.LastVisibleAt >= 0f && Time.realtimeSinceStartup - PredictionSpikeStats.LastVisibleAt < 0.5f;
            string last = PredictionSpikeStats.LastVisibleAt < 0f
                ? "none yet"
                : $"{PredictionSpikeStats.LastVisible * 100f:F1} cm, {Time.realtimeSinceStartup - PredictionSpikeStats.LastVisibleAt:F0} s ago";
            string text =
                $"<b>Prediction feel test</b> (Phase 4 spike)\n"
                + $"Simulated round trip: <b>{2 * oneWay} ms</b> ({oneWay} each way)   measured RTT {rtt} ms\n"
                + $"Gait: {(_running ? "run" : "walk")} (Caps Lock)\n"
                + $"Reconciles: {PredictionSpikeStats.ReconcileCount}\n"
                + (flash ? "<color=#ff6060>" : string.Empty)
                + $"Corrections ≥1 cm: {PredictionSpikeStats.VisibleCount}   ≥5 cm: {PredictionSpikeStats.LargeCount}\n"
                + $"Last: {last}   worst: {PredictionSpikeStats.WorstCorrection * 100f:F1} cm"
                + (flash ? "</color>" : string.Empty)
                + "\n\n[ / ] latency   K server shove   J reset counters";
            // The right edge under the intent buttons: the top left holds the hotbar.
            GUI.Box(new Rect(Screen.width - 482f, 140f, 470f, 170f), text, _style);
        }
    }
}
