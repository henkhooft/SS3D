using System;
using Coimbra;
using FishNet;
using FishNet.Managing;
using FishNet.Transporting;
using SS3D.Core;
using SS3D.Core.Settings;
using SS3D.Logging;
using SS3D.Networking;
using SS3D.Networking.Settings;
using SS3D.UI.Shell.MainMenu;

namespace SS3D.Launcher
{
    /// <summary>
    /// The main menu's connection flow, with no UI: which operation the menu is in (joining, hosting locally, updating),
    /// the network settings and session start for a join or a local host, FishNet's connection events turned into the
    /// dialog's steps and failure reasons, and cancel and stop. It writes the operation fields of the presentation;
    /// <see cref="MainMenuSubSystem"/> owns the view and the saved state, presents, and delegates the connection here
    /// (the tech-debt plan's <c>MainMenuConnectionFlow</c>, TECH_DEBT §1.9).
    /// </summary>
    internal sealed class MainMenuConnectionFlow
    {
        private readonly MainMenuSubSystem _host;
        private readonly MainMenuPresentation _model;
        private readonly Action _changed;
        private readonly Action<MainMenuOperation, string> _failed;
        private ushort _operationPort;
        private bool _subscribed;
#if UNITY_EDITOR
        private (NetworkType Type, string Ckey, string Address, ushort Port)? _editorNetworkSettings;
#endif

        /// <param name="host">The menu: the sender of the flow's log lines.</param>
        /// <param name="model">The menu's presentation; the flow writes its operation fields.</param>
        /// <param name="changed">Presents the model again (a step was reached).</param>
        /// <param name="failed">A join or local host failed and the flow has stopped its connections: the operation and the reason.</param>
        public MainMenuConnectionFlow(MainMenuSubSystem host, MainMenuPresentation model, Action changed, Action<MainMenuOperation, string> failed)
        {
            _host = host;
            _model = model;
            _changed = changed;
            _failed = failed;
        }

        public MainMenuOperation Operation { get; private set; }

        /// <summary>The join being made or last made (or the lost session's server), kept for Retry and the failure dialog.</summary>
        public MainMenuJoinAttempt Join { get; set; }

#if UNITY_EDITOR
        /// <summary>NetworkSettings is an asset: Play Mode writes would otherwise outlive the session.</summary>
        public void RestoreEditorSettings()
        {
            if (_editorNetworkSettings is { } saved)
            {
                NetworkSettings settings = ScriptableSettings.GetOrFind<NetworkSettings>();
                settings.NetworkType = saved.Type;
                settings.Ckey = saved.Ckey;
                settings.ServerAddress = saved.Address;
                settings.ServerPort = saved.Port;
            }
        }
#endif

        public void StartJoin(NetworkSessionSubSystem session, string ckey, string host, ushort port, string token, string displayName)
        {
            NetworkSettings settings = EditableNetworkSettings();
            settings.NetworkType = NetworkType.Client;
            settings.Ckey = ckey;
            settings.ServerAddress = host;
            settings.ServerPort = port;
            LocalPlayer.UpdateAccessToken(string.IsNullOrEmpty(token) ? null : token);

            Operation = MainMenuOperation.Joining;
            Join = new MainMenuJoinAttempt(host, port, displayName, token);
            ClearFailure();
            _model.Screen = MainMenuScreen.Connecting;
            _model.OperationName = displayName;
            _model.OperationAddress = MainMenuAddress.Format(host, port);
            _model.OperationStep = 0;
            Log.Information(_host, "Main menu joining {address} as {ckey}", Logs.Important, _model.OperationAddress, settings.Ckey);
            BeginSession(session);
        }

        public void StartHost(NetworkSessionSubSystem session, string ckey, ushort port)
        {
            NetworkSettings settings = EditableNetworkSettings();
            settings.NetworkType = NetworkType.Host;
            settings.Ckey = ckey;
            settings.ServerAddress = "127.0.0.1";
            settings.ServerPort = port;
            LocalPlayer.UpdateAccessToken(null);

            Operation = MainMenuOperation.Hosting;
            _operationPort = port;
            ClearFailure();
            _model.Screen = MainMenuScreen.Hosting;
            _model.OperationName = "Local session";
            _model.OperationAddress = $"Port {port}";
            _model.OperationStep = 0;
            Log.Information(_host, "Main menu hosting on port {port} as {ckey}", Logs.Important, port, settings.Ckey);
            BeginSession(session);
        }

        /// <summary>The updater started; the menu quits shortly and takes no other operation.</summary>
        public void MarkUpdating()
        {
            Operation = MainMenuOperation.Updating;
        }

        private void BeginSession(NetworkSessionSubSystem session)
        {
            Subscribe();
            ClientConnectionRecovery.EnsureOn(InstanceFinder.NetworkManager);
            ClientConnectionRecovery.Instance.ArmEmptyOfflineScene();
            session.StartNetworkSession();
            ClientConnectionRecovery recovery = ClientConnectionRecovery.Instance;
            if (Operation != MainMenuOperation.None && recovery != null && recovery.State != SessionState.Connecting)
            {
                // StartNetworkSession refused (a previous session still settling) or StartConnection failed.
                Fail(recovery.State == SessionState.WaitingForServer
                    ? "Couldn't start the connection."
                    : "The previous connection is still closing. Try again in a moment.");
            }
        }

        private NetworkSettings EditableNetworkSettings()
        {
            NetworkSettings settings = ScriptableSettings.GetOrFind<NetworkSettings>();
#if UNITY_EDITOR
            _editorNetworkSettings ??= (settings.NetworkType, settings.Ckey, settings.ServerAddress, settings.ServerPort);
#endif
            return settings;
        }

        public bool TryGetSession(out NetworkSessionSubSystem session)
        {
            session = null;
            if (InstanceFinder.NetworkManager == null || !SubSystems.TryGet(out session))
            {
                Log.Error(_host, "Main menu cannot start a session: no NetworkManager or NetworkSessionSubSystem", Logs.Important);
                return false;
            }

            return true;
        }

        private void HandleClientState(ClientConnectionStateArgs args)
        {
            if (Operation is not (MainMenuOperation.Joining or MainMenuOperation.Hosting))
            {
                return;
            }

            if (args.ConnectionState == LocalConnectionState.Started && Operation == MainMenuOperation.Joining)
            {
                SetStep(1);
            }
            else if (args.ConnectionState == LocalConnectionState.Stopped)
            {
                Fail(Operation == MainMenuOperation.Hosting
                    ? $"Couldn't start a local session on port {_operationPort}."
                    : JoinFailureReason());
            }
        }

        private string JoinFailureReason()
        {
            if (ConnectionNotices.HasReason)
            {
                return ConnectionNotices.LastReason;
            }

            // Past the first step the transport had connected, so the server was there.
            return _model.OperationStep == 0
                ? "Couldn't reach the server. Check the address and that it is running."
                : ConnectionNotices.Lost;
        }

        private void HandleServerState(ServerConnectionStateArgs args)
        {
            if (Operation != MainMenuOperation.Hosting)
            {
                return;
            }

            if (args.ConnectionState == LocalConnectionState.Started)
            {
                SetStep(1);
            }
            else if (args.ConnectionState == LocalConnectionState.Stopped)
            {
                Fail($"Couldn't start a local session on port {_operationPort}. Another program may be using it.");
            }
        }

        private void HandleAuthenticated()
        {
            if (Operation == MainMenuOperation.Joining)
            {
                SetStep(2);
            }
        }

        public void SetStep(int step)
        {
            _model.OperationStep = Math.Max(_model.OperationStep, step);
            _changed();
        }

        private void Fail(string reason)
        {
            MainMenuOperation operation = Stop();
            Log.Information(_host, "Main menu {operation} failed: {reason}", Logs.Important, operation, reason);
            _failed(operation, reason);
        }

        public void ClearFailure()
        {
            _model.OperationFailed = false;
            _model.OperationLost = false;
            _model.OperationNeedsToken = false;
            _model.OperationReason = "";
        }

        public void Cancel()
        {
            MainMenuOperation operation = Operation;
            if (operation is not (MainMenuOperation.Joining or MainMenuOperation.Hosting))
            {
                return;
            }

            Stop();
            _model.Screen = operation == MainMenuOperation.Joining ? MainMenuScreen.Servers : MainMenuScreen.Menu;
        }

        /// <summary>Ends the operation and closes its connections (and a local host's server). Returns the operation it ended.</summary>
        private MainMenuOperation Stop()
        {
            MainMenuOperation operation = Operation;
            Unsubscribe();
            Operation = MainMenuOperation.None;
            StopConnections(operation == MainMenuOperation.Hosting);
            return operation;
        }

        private static void StopConnections(bool server)
        {
            NetworkManager networkManager = InstanceFinder.NetworkManager;
            if (networkManager == null)
            {
                return;
            }

            ConnectionNotices.MarkLeavingByChoice();
            networkManager.ClientManager.StopConnection();
            if (server)
            {
                networkManager.ServerManager.StopConnection(true);
            }
        }

        /// <summary>The operation worked: stop listening and take no operation. The connections stay up.</summary>
        public void Complete()
        {
            Unsubscribe();
            Operation = MainMenuOperation.None;
        }

        private void Subscribe()
        {
            NetworkManager networkManager = InstanceFinder.NetworkManager;
            if (_subscribed || networkManager == null)
            {
                return;
            }

            networkManager.ClientManager.OnClientConnectionState += HandleClientState;
            networkManager.ClientManager.OnAuthenticated += HandleAuthenticated;
            networkManager.ServerManager.OnServerConnectionState += HandleServerState;
            _subscribed = true;
        }

        public void Unsubscribe()
        {
            NetworkManager networkManager = InstanceFinder.NetworkManager;
            if (!_subscribed || networkManager == null)
            {
                _subscribed = false;
                return;
            }

            networkManager.ClientManager.OnClientConnectionState -= HandleClientState;
            networkManager.ClientManager.OnAuthenticated -= HandleAuthenticated;
            networkManager.ServerManager.OnServerConnectionState -= HandleServerState;
            _subscribed = false;
        }
    }

    /// <summary>What the main menu is doing: nothing, joining a server, starting a local session, or updating.</summary>
    internal enum MainMenuOperation { None = 0, Joining = 1, Hosting = 2, Updating = 3 }
}
