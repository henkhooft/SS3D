using System.Diagnostics;
using FishNet;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Prediction;
using FishNet.Transporting;
using FishNet.Utility.Template;
using SS3D.Systems.Entities.Humanoid;
using UnityEngine;

namespace SS3D.Systems.Testing.PredictionSpike
{
    /// <summary>
    /// Body network state Phase 4 go/no-go spike (Decision 15): one capsule <see cref="CharacterController"/> walked with
    /// FishNet 4's prediction v2. Its controller (the owner, or the server for an unowned walker) sends the intent each tick;
    /// the server and the owner both step it with SS3D's walking feel (<see cref="MovementInertia"/>, the human's speeds),
    /// and the server's result wins. <see cref="PredictionSpikeStats"/> measures how often and how far the owner is
    /// corrected, and what each walker costs the server. Spike code: not for develop.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PredictedWalkerSpike : TickNetworkBehaviour
    {
        /// <summary>Human.prefab's <c>_movementSpeed</c>.</summary>
        private const float MovementSpeed = 5f;

        /// <summary>Human.prefab's <c>_peacefulRunSpeedFactor</c>.</summary>
        private const float RunSpeedFactor = 0.8f;

        /// <summary>
        /// How fast two overlapping walkers drift apart at full overlap (m/s): above the run speed, so running into someone
        /// stops short of passing through them instead of popping out the far side.
        /// </summary>
        private const float SeparationSpeed = 4.5f;

        /// <summary>A tick's input: where the controller means to walk (world, length up to 1) and whether it runs.</summary>
        public struct WalkInput : IReplicateData
        {
            public Vector3 Intent;
            public bool Run;
            private uint _tick;

            public void Dispose() { }

            public uint GetTick() => _tick;

            public void SetTick(uint value) => _tick = value;
        }

        /// <summary>What the server's step left: everything the next step reads.</summary>
        public struct WalkState : IReconcileData
        {
            public Vector3 Position;
            public Vector3 Movement;
            public Vector3 InertiaRate;
            public float VerticalSpeed;
            private uint _tick;

            public void Dispose() { }

            public uint GetTick() => _tick;

            public void SetTick(uint value) => _tick = value;
        }

        private readonly MovementFeel _feel = new();
        private CharacterController _controller;
        private Vector3 _movement;
        private MovementInertia.State _inertia;
        private float _verticalSpeed;

        /// <summary>The controller's input: the automation's path, or the keyboard in the feel test (<see cref="PredictionFeelDriver"/>).</summary>
        public Vector3 ScriptedIntent { get; set; }

        public bool ScriptedRun { get; set; }

        /// <summary>Owner only: steps this much faster than the server allows (a modified client; 1 for none).</summary>
        public float CheatSpeedFactor { get; set; } = 1f;

        /// <summary>Server only: shoves the walker this far sideways once, on the next ticked step (a desync to measure).</summary>
        public float PendingServerNudge { get; set; }

        /// <summary>A bot that stands in the owner's path (contact window).</summary>
        public const int StandingBot = 100;

        /// <summary>A bot that sweeps back and forth across the owner's path (contact window).</summary>
        public const int SweepingBot = 101;

        /// <summary>Server: an unowned walker's pattern (-1 none; 0 crosses the owner's path; others walk squares).</summary>
        public int BotIndex { get; set; } = -1;

        /// <summary>Server: the owner's last report (<see cref="CmdReport"/>), or null.</summary>
        public static string LastOwnerReport { get; set; }

        /// <summary>Where this peer has the walker now (the owner's predicted present).</summary>
        public Vector3 Position => transform.position;

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            SetTickCallbacks(TickCallback.Tick | TickCallback.PostTick);
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            // Walkers never block each other in the step: each peer sees the others at a different moment, so hard contact
            // corrects the owner every tick and depenetration can pop it out the far side. Separate() pushes them apart.
            foreach (PredictedWalkerSpike other in PredictionSpikeStats.All)
            {
                if (other != null && other != this)
                {
                    Physics.IgnoreCollision(_controller, other._controller);
                }
            }

            PredictionSpikeStats.Register(this);
        }

        public override void OnStopNetwork()
        {
            PredictionSpikeStats.Unregister(this);
            base.OnStopNetwork();
        }

        protected override void TimeManager_OnTick()
        {
            WalkInput input = default;
            if (IsServerInitialized && BotIndex >= 0)
            {
                DriveBot(TimeManager.LocalTick);
            }

            if (IsController)
            {
                input.Intent = Vector3.ClampMagnitude(new Vector3(ScriptedIntent.x, 0f, ScriptedIntent.z), 1f);
                input.Run = ScriptedRun;
            }

            Walk(input);
        }

        protected override void TimeManager_OnPostTick() => CreateReconcile();

        public override void CreateReconcile()
        {
            WalkState state = new()
            {
                Position = transform.position,
                Movement = _movement,
                InertiaRate = _inertia.Rate,
                VerticalSpeed = _verticalSpeed,
            };
            Reconcile(state);
        }

        /// <summary>Server: a bot's intent at <paramref name="tick"/>, the same on every run.</summary>
        private void DriveBot(uint tick)
        {
            if (BotIndex == StandingBot)
            {
                ScriptedIntent = Vector3.zero;
                return;
            }

            if (BotIndex == SweepingBot)
            {
                ScriptedIntent = (tick / 40) % 2 == 0 ? Vector3.forward : Vector3.back;
                ScriptedRun = false;
                return;
            }

            if (BotIndex == 0)
            {
                ScriptedIntent = (tick / 80) % 2 == 0 ? Vector3.forward : Vector3.back;
                ScriptedRun = false;
                return;
            }

            Vector3[] square = { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
            uint leg = (tick / 60 + (uint)BotIndex) % 4;
            ScriptedIntent = square[leg];
            ScriptedRun = (tick / 240 + (uint)BotIndex) % 2 == 0;
        }

        /// <summary>The window's one-way latency on the owner's side too (the simulator delays only what a peer sends).</summary>
        [TargetRpc]
        public void TargetSetup(NetworkConnection connection, int oneWayMs, float packetLoss, float cheatSpeedFactor)
        {
            PredictionSpikeStats.SetLatency(oneWayMs, packetLoss);
            CheatSpeedFactor = cheatSpeedFactor;
        }

        /// <summary>Feel test: the owner picked a new latency; the server delays what it sends by the same amount.</summary>
        [ServerRpc]
        public void CmdSetLatency(int oneWayMs) => PredictionSpikeStats.SetLatency(oneWayMs);

        /// <summary>Feel test: the server alone shoves this walker, so the owner sees what a correction looks like.</summary>
        [ServerRpc]
        public void CmdShove() => PendingServerNudge = 0.35f;

        [ServerRpc]
        public void CmdReport(string report)
        {
            LastOwnerReport = report;
            UnityEngine.Debug.Log(report);
        }

        [Replicate]
        private void Walk(WalkInput input, ReplicateState state = ReplicateState.Invalid, Channel channel = Channel.Unreliable)
        {
            if (_controller == null || !_controller.enabled || !isActiveAndEnabled)
            {
                return;
            }

            long started = Stopwatch.GetTimestamp();
            float delta = (float)TimeManager.TickDelta;

            _movement = MovementInertia.Step(_movement, input.Intent, ref _inertia, delta, _feel);
            float gait = input.Run ? MovementInertia.RunGait * RunSpeedFactor : MovementInertia.WalkGait;
            _verticalSpeed = _controller.isGrounded ? -1f : Mathf.Max(_verticalSpeed + Physics.gravity.y * delta, -20f);
            float cheat = IsOwner && !IsServerInitialized ? CheatSpeedFactor : 1f;
            Vector3 step = _movement * (MovementSpeed * gait * cheat * delta);
            if (IsServerInitialized && state.ContainsTicked() && PendingServerNudge != 0f)
            {
                step.x += PendingServerNudge;
                step.z += PendingServerNudge;
                PendingServerNudge = 0f;
            }

            step += Separate() * delta;
            step.y = _verticalSpeed * delta;
            _controller.Move(step);

            if (IsServerInitialized && state.ContainsTicked())
            {
                PredictionSpikeStats.AddServerStep(Stopwatch.GetTimestamp() - started);
            }
        }

        /// <summary>
        /// Soft contact: a push away from every walker closer than two radii, growing with the overlap up to
        /// <see cref="SeparationSpeed"/>. Each peer pushes with the others where it sees them, so a stale copy costs a small
        /// drift the reconcile smooths, not a snap. Two walkers on the same spot split by object id.
        /// </summary>
        private Vector3 Separate()
        {
            Vector3 push = Vector3.zero;
            float contact = 2f * _controller.radius;
            foreach (PredictedWalkerSpike other in PredictionSpikeStats.All)
            {
                if (other == null || other == this || !other.isActiveAndEnabled)
                {
                    continue;
                }

                Vector3 away = transform.position - other.transform.position;
                away.y = 0f;
                float distance = away.magnitude;
                if (distance >= contact)
                {
                    continue;
                }

                Vector3 direction = distance > 0.001f ? away / distance : (ObjectId < other.ObjectId ? Vector3.right : Vector3.left);
                push += direction * (SeparationSpeed * (contact - distance) / contact);
            }

            return Vector3.ClampMagnitude(push, SeparationSpeed);
        }

        [Reconcile]
        private void Reconcile(WalkState state, Channel channel = Channel.Unreliable)
        {
            _movement = state.Movement;
            _inertia.Rate = state.InertiaRate;
            _verticalSpeed = state.VerticalSpeed;
            // A CharacterController keeps its own copy of the position until the next Move unless it is off while set.
            _controller.enabled = false;
            transform.position = state.Position;
            _controller.enabled = true;
        }
    }
}
