using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using SS3D.Core;
using SS3D.Logging;
using SS3D.Systems.Comms;
using SS3D.Networking;
using UnityEngine;

namespace SS3D.Systems.Rounds
{
    /// <summary>
    /// The server process's lifetime around rounds: the command-line options (<see cref="ServerLifetimeOptions"/>), the
    /// heartbeat file, <see cref="ServerPerf"/>, the last-round restart notice and the exit once the round limit is
    /// reached. <see cref="RoundSubSystem"/> owns one and delegates to it; server only.
    /// </summary>
    internal sealed class ServerLifetime
    {
        private readonly RoundSubSystem _round;
        private ServerLifetimeOptions _lifetime;
        private CancellationTokenSource _heartbeatCts;
        private ServerPerf _serverPerf;

        public ServerLifetime(RoundSubSystem round) => _round = round;

        /// <summary>Server: the current round is the last before <see cref="ExitIfRoundLimitReached"/> quits.</summary>
        public bool RestartsAfterThisRound => _lifetime.ShouldExit(_round.RoundId);

        public void Start()
        {
            _lifetime = ServerLifetimeOptions.Parse(Environment.GetCommandLineArgs());
            (_serverPerf ??= new ServerPerf(_round)).Start();
            if (_lifetime.ExitAfterRounds > 0)
                Log.Information(_round, "Server exits after {rounds} rounds", Logs.ServerOnly, _lifetime.ExitAfterRounds);

            if (string.IsNullOrEmpty(_lifetime.HeartbeatPath))
                return;

            _heartbeatCts = new CancellationTokenSource();
            HeartbeatLoop(_lifetime.HeartbeatPath, _heartbeatCts.Token).Forget();
            Log.Information(_round, "Writing heartbeat to {path}", Logs.ServerOnly, _lifetime.HeartbeatPath);
        }

        public void Stop()
        {
            _serverPerf?.Stop();
            _heartbeatCts?.Cancel();
            _heartbeatCts?.Dispose();
            _heartbeatCts = null;
        }

        /// <summary>Runs on the main thread (PlayerLoop), so a stalled frame stops the heartbeat.</summary>
        private static async UniTaskVoid HeartbeatLoop(string path, CancellationToken cancellationToken)
        {
            TimeSpan interval = TimeSpan.FromSeconds(ServerLifetimeOptions.HeartbeatSeconds);
            bool warned = false;
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    File.WriteAllText(path, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    if (!warned)
                        Debug.LogWarning($"[Rounds] Could not write heartbeat {path}: {exception.Message}");
                    warned = true;
                }

                if (await UniTask.Delay(interval, ignoreTimeScale: true, cancellationToken: cancellationToken).SuppressCancellationThrow())
                    return;
            }
        }

        /// <summary>Warns OOC chat that this round is the last before the restart; no-op on other rounds.</summary>
        public void AnnounceRestartIfLastRound()
        {
            if (!RestartsAfterThisRound || !SubSystems.TryGet(out CommsSubSystem comms))
                return;

            Log.Information(_round, ServerLifetimeOptions.RestartNotice, Logs.ServerOnly);
            comms.PostOocSystem(OocChannel.Ooc, ServerLifetimeOptions.RestartNotice);
        }

        /// <summary>After a reset: quits once the configured number of rounds has run.</summary>
        public void ExitIfRoundLimitReached()
        {
            if (!_lifetime.ShouldExit(_round.RoundId))
                return;

            Log.Information(_round, "Round limit {rounds} reached; exiting for a fresh process", Logs.ServerOnly, _lifetime.ExitAfterRounds);
            Stop();
#if !UNITY_EDITOR
            ConnectionNotices.DisconnectAll(_round.NetworkManager, DisconnectCode.ServerRestarting);
            QuitOnceClientsAreTold().Forget();
#endif
        }

        /// <summary>The notice goes out on a later tick; quitting in this frame would drop the reason.</summary>
        private static async UniTaskVoid QuitOnceClientsAreTold()
        {
            await UniTask.Delay(TimeSpan.FromSeconds(ConnectionNotices.GraceSeconds), ignoreTimeScale: true);
            UnityEngine.Application.Quit(0);
        }
    }
}
