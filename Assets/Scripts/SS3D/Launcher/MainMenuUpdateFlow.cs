using System;
using System.Collections;
using SS3D.Logging;
using SS3D.UI.Shell.MainMenu;
using UnityEngine;

namespace SS3D.Launcher
{
    /// <summary>
    /// The main menu's self-update, with no UI: the once-per-process check for a newer stable release, and
    /// <b>Update and restart</b> (start the updater, show the Update dialog, quit). It writes the update dialog's fields of
    /// the presentation; <see cref="MainMenuSubSystem"/> presents and delegates the update here. Its coroutines run on the menu.
    /// </summary>
    internal sealed class MainMenuUpdateFlow
    {
        private readonly MainMenuSubSystem _host;
        private readonly MainMenuPresentation _model;
        private readonly Action _changed;
        private bool _checkStarted;

        /// <param name="host">The menu: runs the coroutines and sends the log lines.</param>
        /// <param name="model">The menu's presentation; the flow writes the update dialog's fields.</param>
        /// <param name="changed">Asks the menu to present again (the release check finished).</param>
        public MainMenuUpdateFlow(MainMenuSubSystem host, MainMenuPresentation model, Action changed)
        {
            _host = host;
            _model = model;
            _changed = changed;
        }

        /// <summary>The newer stable release's tag (<c>vX.Y.Z</c>), or null when there is none or the check hasn't answered.</summary>
        public string LatestTag { get; private set; }

        /// <summary>Starts the updater, or opens the releases page when it can't update itself or no newer release is known.</summary>
        public void StartUpdate(MainMenuConnectionFlow connection)
        {
            if (LatestTag == null || !UpdaterLauncher.CanSelfUpdate)
            {
                UnityEngine.Application.OpenURL(ReleaseCheck.ReleasesPage);
                return;
            }

            if (!UpdaterLauncher.TryStart(out string error))
            {
                _model.UpdateMessage = error;
                return;
            }

            connection.MarkUpdating();
            _model.Screen = MainMenuScreen.Updating;
            _model.OperationName = $"SS3D {LatestTag}";
            _model.OperationAddress = "The game restarts when the update is done.";
            _model.OperationStep = 0;
            _host.StartCoroutine(QuitForUpdate());
        }

        private static IEnumerator QuitForUpdate()
        {
            // Let the dialog draw; the updater waits for this process to exit.
            yield return new WaitForSecondsRealtime(1.5f);
            Quit();
        }

        public static void Quit()
        {
            UnityEngine.Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }

        public void StartUpdateCheck()
        {
            if (_checkStarted || UnityEngine.Application.isEditor)
            {
                return;
            }

            _checkStarted = true;
            _host.StartCoroutine(ReleaseCheck.Run(UnityEngine.Application.version, tag =>
            {
                LatestTag = tag;
                if (tag != null)
                {
                    Log.Information(_host, "Newer stable release available: {tag}", Logs.Important, tag);
                }

                _changed();
            }));
        }
    }
}
