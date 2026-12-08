using System;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using SS3D.Core;
using SS3D.Logging;
using SS3D.Systems.Comms;
using SS3D.Systems.PlayerControl;
using SS3D.Systems.Rounds.Messages;

namespace SS3D.Systems.Rounds
{
    public sealed partial class RoundSubSystem
    {
        private readonly AutoStartCountdown _autoStart = new();
        private CancellationTokenSource _autoStartCts;

        private readonly SyncVar<bool> _autoStartEnabled = new();
        private readonly SyncVar<bool> _autoStartHeld = new();
        private readonly SyncVar<int> _autoStartSeconds = new();

        /// <summary>The server starts rounds on its own (<see cref="ServerSettings.AutoStart"/>).</summary>
        public bool AutoStartEnabled => _autoStartEnabled.Value;
        /// <summary>An admin hold or failed load paused auto-start until an admin starts a round.</summary>
        public bool AutoStartHeld => _autoStartHeld.Value;
        /// <summary>Seconds left on the lobby auto-start countdown; 0 when not counting.</summary>
        public int AutoStartSecondsLeft => _autoStartSeconds.Value;

        [Server]
        private void StartAutoStartLoop()
        {
            StopAutoStartLoop();
            _autoStartCts = new CancellationTokenSource();
            AutoStartLoop(_autoStartCts.Token).Forget();
        }

        [Server]
        private void StopAutoStartLoop()
        {
            _autoStartCts?.Cancel();
            _autoStartCts?.Dispose();
            _autoStartCts = null;
        }

        private async UniTaskVoid AutoStartLoop(CancellationToken cancellationToken)
        {
            TimeSpan second = TimeSpan.FromSeconds(1);
            while (!cancellationToken.IsCancellationRequested)
            {
                if (await UniTask.Delay(second, ignoreTimeScale: true, cancellationToken: cancellationToken)
                        .SuppressCancellationThrow())
                    return;

                TickAutoStart();
            }
        }

        [Server]
        private void TickAutoStart()
        {
            bool idle = CurrentRoundState is RoundState.Stopped or RoundState.Ended;
            int connected = SubSystems.TryGet(out PlayerSubSystem players)
                ? players.OnlinePlayers.Count(player => player != null)
                : 0;
            bool start = _autoStart.Tick(Settings.AutoStart, idle, connected, Settings.MinimumConnected,
                Settings.CountdownSeconds);
            _autoStartEnabled.Value = Settings.AutoStart;
            _autoStartHeld.Value = _autoStart.Held;
            _autoStartSeconds.Value = _autoStart.SecondsLeft;
            if (!start)
                return;

            int ready = SubSystems.TryGet(out ReadyPlayersSubSystem readyPlayers)
                ? readyPlayers.EffectiveReadyCount(Settings.AllConnectedReady)
                : 0;
            Log.Information(this, "Auto-starting round with {connected} connected and {ready} ready players",
                Logs.ServerOnly, connected, ready);
            RequestRoundStateChange(new ChangeRoundStateMessage(true));
        }

        /// <summary>An admin start lifts a hold; an admin cancel or a failed load sets one.</summary>
        [Server]
        private void SetAutoStartHeld(bool held, string reason)
        {
            if (!Settings.AutoStart || _autoStart.Held == held)
                return;

            _autoStart.Held = held;
            _autoStartHeld.Value = held;
            _autoStartSeconds.Value = held ? 0 : _autoStartSeconds.Value;
            Log.Information(this, held ? "Auto-start held: {reason}" : "Auto-start resumed: {reason}", Logs.ServerOnly, reason);
            if (held && SubSystems.TryGet(out CommsSubSystem comms))
                comms.PostOocSystem(OocChannel.Admin, $"Auto-start is held ({reason}). Start a round to resume it.");
        }

        /// <summary>Posts the 5- and 1-minute warnings during an Ongoing round.</summary>
        [Server]
        private void PostRoundEndWarning(int secondsLeft)
        {
            string warning = RoundEndWarnings.For(secondsLeft);
            if (warning == null || !SubSystems.TryGet(out CommsSubSystem comms))
                return;

            Log.Information(this, warning, Logs.ServerOnly);
            comms.SendAnnouncement(warning);
            comms.PostOocSystem(OocChannel.Ooc, warning);
            Lifetime.AnnounceRestartIfLastRound();
        }
    }
}
