using System;
using System.Collections;
using System.Collections.Generic;
using Coimbra;
using SS3D.Application;
using SS3D.Core;
using SS3D.Core.Behaviours;
using SS3D.Core.Settings;
using SS3D.Data.Generated;
using SS3D.Logging;
using SS3D.Networking;
using SS3D.Networking.Settings;
using SS3D.Networking.Status;
using SS3D.Systems.Audio;
using SS3D.Systems.Settings;
using SS3D.UI.Shell;
using SS3D.UI.Shell.Catalog;
using SS3D.UI.Shell.MainMenu;
using SS3D.UI.SettingsPanel;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace SS3D.Launcher
{
    /// <summary>
    /// Client main menu. Shows <see cref="MainMenuView"/> on the shell's Modal layer whenever the
    /// Launcher scene loads (no command-line args, or <c>-forceLauncher</c> / the editor Launcher
    /// toggle), and drives join, local host, server status and the update button from it. The view
    /// is DDOL with the shell, so a rejected join that swaps the scenes for Empty keeps its dialog.
    /// A join stays on that dialog, over the loaded Game scene, until the server accepts the login;
    /// a lost session comes back to it from the Game scene with the reason.
    /// </summary>
    public sealed class MainMenuSubSystem : SubSystem
    {
        public const ushort DefaultPort = 1151;
        private const string DiscordUrl = "https://discord.gg/3ny9tdH";
        private const string ArtCreditsUrl = "https://github.com/RE-SS3D/SS3D-Art";
        private const string RebuildMenuPath = "SS3D → Data → Rebuild All UI Catalogs";
        private const int MaxNameLength = 32;

        private const int LoggingInStep = 3;

        /// <summary>The Starting local session dialog's steps (MainMenuView): Starting host, Loading world, Opening lobby.</summary>
        private const int HostingSteps = 3;

        /// <summary>How long the held hosting dialog shows each of its last steps, in real seconds.</summary>
        private const float HostingStepSeconds = 0.35f;

        private readonly MainMenuPresentation _model = new();
        private readonly Dictionary<string, ServerStatusResult> _results = new();
        private readonly HashSet<string> _expanded = new();
        private MainMenuAssetCatalog _catalog;
        private MainMenuView _view;
        private MainMenuStore _store;
        private MainMenuState _state;
        private ServerStatusQuery _query;
        private bool _advanced;
        private string _portText = "";
        private string _address = "";
        private string _addressError = "";
        private string _localError = "";
        private DateTime? _checkedAt;
        private bool _presentPending;

        /// <summary>The hosting dialog is held over the lobby while its last steps play; the menu takes no input.</summary>
        private bool _holding;
        private MenuMusicSubSystem _music;
        private PlayerSettingsPanel _settingsPanel;
        private PlayerSettingsSubSystem _playerSettings;
        private (bool On, float Volume) _shownMusic;
        private MainMenuAmbience _ambience;
        private AudioListener _listener;
        private float _nextListenerCheck;

        /// <summary>Join, local host and update operations: settings, session start, steps and failures. Created in OnAwake.</summary>
        private MainMenuConnectionFlow _connection;

        /// <summary>The release check and Update and restart. Created in OnAwake.</summary>
        private MainMenuUpdateFlow _update;
        private bool _lostPending;

        public bool IsVisible => _view != null;

        public MainMenuView View => _view;

        protected override void OnAwake()
        {
            base.OnAwake();
            _connection = new MainMenuConnectionFlow(this, _model, Present, HandleOperationFailed);
            _update = new MainMenuUpdateFlow(this, _model, RequestPresent);
            if (UnityEngine.Application.isBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                return;
            }

            SceneManager.sceneLoaded += HandleSceneLoaded;
            ClientConnectionRecovery.ConnectionLost += HandleConnectionLost;
            ConnectionNotices.LoginAccepted += HandleLoginAccepted;
        }

        protected override void OnDestroyed()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            ClientConnectionRecovery.ConnectionLost -= HandleConnectionLost;
            ConnectionNotices.LoginAccepted -= HandleLoginAccepted;
            Hide();
#if UNITY_EDITOR
            // NetworkSettings is an asset: Play Mode writes would otherwise outlive the session.
            _connection?.RestoreEditorSettings();
#endif
            base.OnDestroyed();
        }

        private void HandleSceneLoaded(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            if (scene.name == Scenes.Launcher)
            {
                Show();
            }
            else if (scene.name == Scenes.Game && IsVisible && !_model.OperationFailed)
            {
                if (_connection.Operation == MainMenuOperation.Joining)
                {
                    // Not joined yet: the login can still be refused. Game brings its own listener.
                    RemoveListener();
                    _connection.SetStep(LoggingInStep);
                    return;
                }

                bool hosting = _connection.Operation == MainMenuOperation.Hosting;
                CompleteOperation();
                if (hosting)
                {
                    StartCoroutine(HoldHostingDialog());
                    return;
                }

                Hide(true);
            }
        }

        /// <summary>
        /// A local host starts its session and loads Game within one frame, so its dialog would show for that frame only.
        /// Hold it over the lobby while its last steps play (about a second), then hand over to the lobby.
        /// </summary>
        private IEnumerator HoldHostingDialog()
        {
            _holding = true;
            try
            {
                for (int step = Math.Max(_model.OperationStep, 1); step <= HostingSteps; step++)
                {
                    if (_view == null) yield break;
                    _model.OperationStep = step;
                    Present();
                    float until = Time.realtimeSinceStartup + HostingStepSeconds;
                    while (Time.realtimeSinceStartup < until)
                    {
                        if (_view == null) yield break;
                        // The lobby attaches to the same layer once Game loads; stay above it.
                        _view.Root.BringToFront();
                        yield return null;
                    }
                }
            }
            finally
            {
                _holding = false;
            }

            if (_view != null) Hide(true);
        }

        private void HandleLoginAccepted()
        {
            if (_connection.Operation == MainMenuOperation.Joining)
            {
                CompleteOperation();
                Hide(true);
            }
        }

        /// <summary>A session dropped with no menu up: go back to it and open the dialog there.</summary>
        private void HandleConnectionLost()
        {
            if (!string.IsNullOrEmpty(ScriptableSettings.GetOrFind<ApplicationSettings>().ActiveTestScriptPath)
                || !SubSystems.TryGet(out NetworkSessionSubSystem session))
            {
                return;
            }

            if (ScriptableSettings.GetOrFind<NetworkSettings>().NetworkType == NetworkType.Client)
            {
                _lostPending = true;
            }
            else
            {
                _localError = "The local session ended unexpectedly.";
            }

            session.LeaveToMainMenu();
        }

        private void Update()
        {
            if (_view == null)
            {
                return;
            }

            if (Time.unscaledTime >= _nextListenerCheck)
            {
                _nextListenerCheck = Time.unscaledTime + 0.5f;
                EnsureListener();
            }

            if (_ambience.Tick(_model, Time.unscaledTime)) _view.PresentWallpaper(_model);

            _query?.Tick();
            if (_presentPending && !IsEditingServerList())
            {
                Present();
            }
        }

        public void Show()
        {
            if (_view != null)
            {
                return;
            }

            if (_catalog == null && !UiCatalogRuntimeLoader.TryLoad(MainMenuAssetPaths.ResourcesCatalogName, RebuildMenuPath, this, out _catalog))
            {
                return;
            }

            if (!SubSystems.TryGet(out UiShellSubSystem shell) || !shell.TryGetLayer(UiLayer.Modal, out VisualElement layer))
            {
                Log.Error(this, "Main menu needs the UI shell's Modal layer", Logs.Important);
                return;
            }

            _store ??= new MainMenuStore(MainMenuStore.DefaultPath);
            if (_state == null)
            {
                bool saved = _store.TryLoad(DefaultPort, out _state);
                if (!saved || string.IsNullOrWhiteSpace(_state.PlayerName))
                {
                    _state.PlayerName = DefaultPlayerName();
                }

                _portText = _state.LocalPort.ToString();
            }

            ClientConnectionRecovery.FailureUiOwnedElsewhere = true;
            // Back from a round: the game may have locked or hidden the cursor.
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;
            _view = new MainMenuView(_catalog);
            _view.CommandIssued += HandleCommand;
            _view.FieldChanged += HandleField;
            _view.Attach(layer);
            _model.Screen = MainMenuScreen.Menu;
            AttachSettings();
            _ambience ??= new MainMenuAmbience(gameObject, _catalog);
            _ambience.Show(_model, Time.unscaledTime);

            // The music service outlives the menu (lobby effort Decision 15). A fresh launcher visit starts the
            // current track from the beginning.
            if (SubSystems.TryGet(out _music))
            {
                _music.Restart();
                _music.TrackChanged += RequestPresent;
            }

            EnsureListener();
            _query ??= new ServerStatusQuery();
            _query.Completed += HandleStatus;
            RefreshStatuses();
            _update.StartUpdateCheck();
            if (_lostPending)
            {
                ShowConnectionLost();
            }

            Present();
        }

        public void Hide() => Hide(false);

        /// <summary>
        /// <paramref name="toSession"/>: the menu hides because a session loaded (hosted or joined). The music it was
        /// playing then carries on into the lobby.
        /// </summary>
        private void Hide(bool toSession)
        {
            _connection?.Unsubscribe();
            if (_music != null)
            {
                _music.TrackChanged -= RequestPresent;
                if (toSession) _music.HandOverToLobby();
                else _music.SetMainMenu(false);
                _music = null;
            }

            _ambience?.Stop();
            RemoveListener();
            if (_query != null)
            {
                _query.Completed -= HandleStatus;
                _query.Dispose();
                _query = null;
            }

            DetachSettings();
            if (_view != null)
            {
                _view.CommandIssued -= HandleCommand;
                _view.FieldChanged -= HandleField;
                _view.Detach();
                _view = null;
            }

            ClientConnectionRecovery.FailureUiOwnedElsewhere = false;
        }

        private void HandleCommand(MainMenuCommand command, string id)
        {
            if (_holding)
            {
                return;
            }

            if (_connection.Operation != MainMenuOperation.None && command != MainMenuCommand.Cancel)
            {
                return;
            }

            switch (command)
            {
                case MainMenuCommand.Join:
                    _model.Screen = MainMenuScreen.Servers;
                    RefreshStatuses();
                    break;
                case MainMenuCommand.PlayLocally:
                    StartHost();
                    break;
                case MainMenuCommand.ToggleAdvanced:
                    _advanced = !_advanced;
                    break;
                case MainMenuCommand.Settings:
                    _model.Screen = MainMenuScreen.Settings;
                    break;
                case MainMenuCommand.Back when _model.Screen == MainMenuScreen.Settings && _settingsPanel != null:
                    // Esc: the panel cancels a key capture or a pending display change first, else goes back.
                    _settingsPanel.ConsumeEscape();
                    return;
                case MainMenuCommand.Back:
                    if (_model.OperationFailed)
                    {
                        BackToServers();
                    }
                    else
                    {
                        _model.Screen = MainMenuScreen.Menu;
                    }

                    break;
                case MainMenuCommand.Retry:
                    if (_model.OperationFailed)
                    {
                        StartJoin(_connection.Join.Host, _connection.Join.Port, _connection.Join.Token, _connection.Join.Name);
                    }

                    break;
                case MainMenuCommand.Quit:
                    MainMenuUpdateFlow.Quit();
                    return;
                case MainMenuCommand.Refresh:
                    RefreshStatuses();
                    break;
                case MainMenuCommand.Discord:
                    UnityEngine.Application.OpenURL(DiscordUrl);
                    return;
                case MainMenuCommand.Credits:
                    UnityEngine.Application.OpenURL(ArtCreditsUrl);
                    return;
                case MainMenuCommand.Connect:
                    ConnectToAddress();
                    break;
                case MainMenuCommand.Update:
                case MainMenuCommand.ServerUpdate:
                    _update.StartUpdate(_connection);
                    break;
                case MainMenuCommand.Cancel:
                    _connection.Cancel();
                    break;
                case MainMenuCommand.ServerJoin:
                    if (_state.Find(id) is { } server)
                    {
                        StartJoin(server.Host, (ushort)server.Port, server.AdminToken, DisplayName(server));
                    }

                    break;
                case MainMenuCommand.ServerDetails:
                    if (!_expanded.Remove(id))
                    {
                        _expanded.Add(id);
                    }

                    break;
                case MainMenuCommand.ToggleMusic:
                    _playerSettings?.SetMenuMusic(!MusicOn);
                    break;
                case MainMenuCommand.NextTrack:
                    _music?.Next();
                    break;
                case MainMenuCommand.ServerRemove:
                    _state.Recent.RemoveAll(s => s.Id == id);
                    _expanded.Remove(id);
                    _results.Remove(id);
                    Save();
                    break;
            }

            Present();
        }

        private void HandleField(MainMenuField field, string id, string value)
        {
            switch (field)
            {
                case MainMenuField.PlayerName:
                    // Kept untrimmed while typing (re-presenting a trimmed value would eat spaces).
                    _state.PlayerName = value ?? "";
                    Save();
                    Present();
                    break;
                case MainMenuField.Port:
                    _portText = value ?? "";
                    if (MainMenuAddress.TryParsePort(_portText, out ushort port))
                    {
                        _state.LocalPort = port;
                        Save();
                    }

                    _localError = "";
                    Present();
                    break;
                case MainMenuField.MusicVolume:
                    if (float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float volume)
                        && SubSystems.TryGet(out PlayerSettingsSubSystem playerSettings))
                    {
                        playerSettings.SetVolume(PlayerVolume.Music, volume);
                        if (volume > 0 && !MusicOn) playerSettings.SetMenuMusic(true);
                    }

                    break;
                case MainMenuField.Address:
                    _address = value ?? "";
                    _addressError = "";
                    break;
                case MainMenuField.ServerName:
                    if (_state.Find(id) is { } named)
                    {
                        named.Name = (value ?? "").Trim();
                        Save();
                    }

                    break;
                case MainMenuField.OperationToken:
                    if (_connection.Join != null && _connection.Join.SetToken(_state, value))
                    {
                        Save();
                    }

                    _model.OperationToken = value ?? "";
                    break;
                case MainMenuField.AdminToken:
                    if (_state.Find(id) is { } tokened)
                    {
                        tokened.AdminToken = value ?? "";
                        Save();
                    }

                    break;
            }
        }

        private void ConnectToAddress()
        {
            if (!MainMenuAddress.TryParse(_address, DefaultPort, out string host, out ushort port, out string error))
            {
                _addressError = error;
                return;
            }

            RecentServer known = _state.Find($"{host}:{port}");
            StartJoin(host, port, known?.AdminToken ?? "", known != null ? DisplayName(known) : "Direct connect");
        }

        private void StartJoin(string host, ushort port, string token, string displayName)
        {
            if (string.IsNullOrWhiteSpace(_state.PlayerName) || !_connection.TryGetSession(out NetworkSessionSubSystem session))
            {
                return;
            }

            _addressError = "";
            _connection.StartJoin(session, _state.PlayerName.Trim(), host, port, token, displayName);
        }

        private void StartHost()
        {
            if (string.IsNullOrWhiteSpace(_state.PlayerName) || !_connection.TryGetSession(out NetworkSessionSubSystem session))
            {
                return;
            }

            if (!MainMenuAddress.TryParsePort(_portText, out ushort port))
            {
                _localError = "The port must be a number from 1 to 65535.";
                _advanced = true;
                return;
            }

            _localError = "";
            _connection.StartHost(session, _state.PlayerName.Trim(), port);
        }

        /// <summary>The flow stopped a failed join or local host: a host's reason shows under Play locally, a join's holds the dialog.</summary>
        private void HandleOperationFailed(MainMenuOperation operation, string reason)
        {
            if (operation == MainMenuOperation.Hosting)
            {
                _localError = reason;
                _model.Screen = MainMenuScreen.Menu;
            }
            else
            {
                ShowFailure(reason);
            }

            Present();
        }

        /// <summary>Holds the dialog on the failure until the player retries or goes back.</summary>
        private void ShowFailure(string reason)
        {
            _model.Screen = MainMenuScreen.Connecting;
            _model.OperationFailed = true;
            _model.OperationReason = reason;
            _model.OperationNeedsToken = ConnectionNotices.LastCode == DisconnectCode.AdminToken;
            _model.OperationToken = _connection.Join.Token;
            if (_connection.Join.RecordRefusal(_state, reason, DateTime.Now.ToString("HH:mm")))
            {
                Save();
            }
        }

        private void ShowConnectionLost()
        {
            _lostPending = false;
            NetworkSettings settings = ScriptableSettings.GetOrFind<NetworkSettings>();
            string address = MainMenuAddress.Format(settings.ServerAddress, settings.ServerPort);
            RecentServer known = _state.Find($"{settings.ServerAddress}:{settings.ServerPort}");
            _connection.Join = new MainMenuJoinAttempt(settings.ServerAddress, settings.ServerPort,
                known != null ? DisplayName(known) : address, known?.AdminToken ?? LocalPlayer.AccessToken);
            _model.OperationName = _connection.Join.Name;
            _model.OperationAddress = address;
            _model.OperationLost = true;
            ShowFailure(ConnectionNotices.LastReason);
        }

        private void BackToServers()
        {
            // A first-time address has no row to carry the reason.
            if (_state.Find(_connection.Join.Id) == null)
            {
                _addressError = _model.OperationReason;
            }

            _connection.ClearFailure();
            _model.Screen = MainMenuScreen.Servers;
            RefreshStatuses();
        }

        /// <summary>The join worked (login accepted, or a local session's Game loaded): remember the server, newest first.</summary>
        private void CompleteOperation()
        {
            if (_connection.Operation == MainMenuOperation.Joining)
            {
                string reported = _results.TryGetValue(_connection.Join.Id, out ServerStatusResult result) && result.Reachable ? result.Status.Name : "";
                _connection.Join.Complete(_state, reported);
                Save();
            }

            _connection.Complete();
        }

        private void RefreshStatuses()
        {
            if (_query == null)
            {
                return;
            }

            foreach (RecentServer server in _state.Recent)
            {
                _query.Query(server.Id, server.Host, (ushort)server.Port);
            }
        }

        private void HandleStatus(string id, ServerStatusResult result)
        {
            _results[id] = result;
            if (!_state.Recent.Exists(s => _query.IsPending(s.Id)))
            {
                _checkedAt = DateTime.Now;
            }

            RequestPresent();
        }

        private void RequestPresent()
        {
            if (IsEditingServerList())
            {
                // Re-presenting rebuilds the list and would drop focus from a field being typed in.
                _presentPending = true;
                return;
            }

            Present();
        }

        private bool IsEditingServerList()
        {
            if (_view?.Root.panel?.focusController?.focusedElement is not VisualElement focused)
            {
                return false;
            }

            VisualElement content = _view.Root.Q("server-content");
            return content != null && content.Contains(focused);
        }

        private void Present()
        {
            _presentPending = false;
            if (_view == null)
            {
                return;
            }

            UpdateMusic();
            _ambience?.UpdateVideo(_model);
            if (_model.Screen != MainMenuScreen.Settings) _settingsPanel?.CancelTransient();
            _model.MusicOn = MusicOn;
            _model.MusicTitle = _music?.Title ?? "";
            _model.MusicVolume = SubSystems.TryGet(out PlayerSettingsSubSystem playerSettings) ? playerSettings.Settings.Audio.Music : 0.8f;
            _model.PlayerName = _state.PlayerName;
            _model.Port = _portText;
            _model.Version = UnityEngine.Application.version;
            _model.UpdateAvailable = _update.LatestTag != null;
            _model.LatestVersion = _update.LatestTag?.TrimStart('v') ?? "";
            _model.CanSelfUpdate = UpdaterLauncher.CanSelfUpdate;
            _model.FirstLaunch = _state.Recent.Count == 0;
            _model.Advanced = _advanced;
            _model.Address = _address;
            _model.AddressError = _addressError;
            _model.LocalError = _localError;
            _model.PublicList = MainMenuPublicListState.Empty;
            _model.Public = Array.Empty<MainMenuServerPresentation>();

            bool checking = _query != null && _state.Recent.Exists(s => _query.IsPending(s.Id));
            _model.CheckedText = checking ? "Checking…" : _checkedAt is { } at ? $"Checked {at:HH:mm}" : "";

            List<MainMenuServerPresentation> recent = new();
            int needUpdate = 0;
            foreach (RecentServer server in _state.Recent)
            {
                ServerStatusResult? result = _results.TryGetValue(server.Id, out ServerStatusResult r) ? r : null;
                MainMenuServerPresentation row = MainMenuServers.Present(server, result, _expanded.Contains(server.Id), ProtocolVersion.Current);
                needUpdate += row.State == MainMenuServerState.NeedsUpdate ? 1 : 0;
                recent.Add(row);
            }

            _model.Recent = recent;
            if (_connection.Operation != MainMenuOperation.Updating)
            {
                _model.UpdateMessage = needUpdate switch
                {
                    0 => "",
                    1 => "1 server in your list needs it.",
                    _ => $"{needUpdate} servers in your list need it.",
                };
            }

            _view.Present(_model);
        }

        /// <summary>Music plays on the menu, server list, settings and while connecting; not while hosting or updating.</summary>
        private void UpdateMusic()
        {
            bool screen = _model.Screen is MainMenuScreen.Menu or MainMenuScreen.Servers or MainMenuScreen.Settings or MainMenuScreen.Connecting;
            _music?.SetMainMenu(_view != null && screen);
        }

        /// <summary>Menu music on/off is a player setting (Audio › Menu music), shared with the sidebar toggle and the lobby.</summary>
        private bool MusicOn => _playerSettings == null || _playerSettings.Settings.Audio.MenuMusic;

        /// <summary>The shared Settings screen fills the settings panel; Back returns to the menu.</summary>
        private void AttachSettings()
        {
            if (!SubSystems.TryGet(out _playerSettings)) return;
            if (!_state.MusicOn)
            {
                _playerSettings.SetMenuMusic(false);
                _state.MusicOn = true;
                Save();
            }

            _settingsPanel = new PlayerSettingsPanel(_view.SettingsHost, _view.Root, _playerSettings, "Main menu", true);
            _settingsPanel.BackRequested += () =>
            {
                _model.Screen = MainMenuScreen.Menu;
                Present();
            };
            _shownMusic = (MusicOn, _playerSettings.Settings.Audio.Music);
            _playerSettings.Changed += HandlePlayerSettingsChanged;
        }

        private void DetachSettings()
        {
            if (_playerSettings != null) _playerSettings.Changed -= HandlePlayerSettingsChanged;
            _settingsPanel?.Dispose();
            _settingsPanel = null;
        }

        /// <summary>Only the music row mirrors player settings; other changes leave the menu alone.</summary>
        private void HandlePlayerSettingsChanged()
        {
            if (_view == null) return;
            (bool On, float Volume) music = (MusicOn, _playerSettings.Settings.Audio.Music);
            if (music == _shownMusic) return;
            bool toggled = music.On != _shownMusic.On;
            _shownMusic = music;
            UpdateMusic();
            // The sidebar stays visible beside Settings: keep its music slider in step with the Music row.
            if (toggled || _model.Screen == MainMenuScreen.Settings) RequestPresent();
        }

        /// <summary>A failed join swaps the Launcher scene (and its camera's listener) for Empty; keep the music audible.</summary>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("SS3D", "SS3D0003:Don't search the scene for objects", Justification = "AudioListener is a Unity type no SS3D code can register (TECH_DEBT 1.12).")]
        private void EnsureListener()
        {
            if (_listener == null && FindAnyObjectByType<AudioListener>() == null)
            {
                _listener = gameObject.AddComponent<AudioListener>();
            }
        }

        private void RemoveListener()
        {
            if (_listener != null)
            {
                Destroy(_listener);
                _listener = null;
            }
        }

        private static string DisplayName(RecentServer server) =>
            string.IsNullOrWhiteSpace(server.Name) ? server.Address : server.Name;

        private void Save() => _store?.Save(_state);

        private static string DefaultPlayerName()
        {
            string name = (Environment.UserName ?? "").Trim();
            if (name.Length > MaxNameLength)
            {
                name = name.Substring(0, MaxNameLength);
            }

            return name;
        }
    }
}
