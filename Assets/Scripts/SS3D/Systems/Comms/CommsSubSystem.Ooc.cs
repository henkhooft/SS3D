using FishNet.Transporting;
using System;
using System.Collections.Generic;
using FishNet;
using FishNet.Connection;

namespace SS3D.Systems.Comms
{
    /// <summary>
    /// OOC / LOOC / Admin / dead chat (comms.md §7). Senders are resolved from the connection; the
    /// server keeps a bounded OOC and Admin history for clients that join later. Admins can mute OOC
    /// mid-round (<see cref="ServerSetOocMuted"/>); the server refuses it, never a client-side hide.
    /// The server-side routing, history and rate limiting live in <see cref="OocChatServer"/>.
    /// </summary>
    public partial class CommsSubSystem
    {
        private OocChatServer _oocServer;

        private readonly OocChatHistory _clientOocLog = new(OocChatServer.OocHistoryCapacity);

        /// <summary>Client: the received chat lines (all channels) in server order.</summary>
        public IEnumerable<OocChatMessage> OocLog => _clientOocLog.Messages;

        /// <summary>Client: increments whenever <see cref="OocLog"/> changes.</summary>
        public int OocLogVersion { get; private set; }

        public event Action<OocChatMessage> OocMessageReceived;

        /// <summary>Server: global OOC is muted (round-config.md §2). LOOC, dead chat and admin chat are unaffected.</summary>
        public bool OocMuted { get; private set; }

        /// <summary>The server-side OOC collaborator, created on first use.</summary>
        private OocChatServer OocServer => _oocServer ??= new OocChatServer(this, _serverLog);

        /// <summary>Server: mutes or unmutes OOC (Server Settings); <paramref name="announce"/> tells everyone in the OOC chat.</summary>
        public void ServerSetOocMuted(bool muted, bool announce = true)
        {
            if (!IsServerInitialized || OocMuted == muted) return;
            OocMuted = muted;
            if (announce) PostOocSystem(OocChannel.Ooc, muted ? "An admin has muted OOC." : "An admin has turned OOC back on.");
        }

        private void RegisterOocBroadcasts()
        {
            InstanceFinder.ClientManager.RegisterBroadcast<OocChatMessage>(OnClientReceiveOoc);
            InstanceFinder.ServerManager.RegisterBroadcast<OocChatSendMessage>(OocServer.OnServerReceiveOocSend);
            InstanceFinder.ServerManager.RegisterBroadcast<OocChatHistoryRequest>(OocServer.OnServerReceiveOocHistoryRequest);
        }

        private void UnregisterOocBroadcasts()
        {
            if (InstanceFinder.ClientManager != null)
                InstanceFinder.ClientManager.UnregisterBroadcast<OocChatMessage>(OnClientReceiveOoc);
            if (InstanceFinder.ServerManager != null)
            {
                InstanceFinder.ServerManager.UnregisterBroadcast<OocChatSendMessage>(OocServer.OnServerReceiveOocSend);
                InstanceFinder.ServerManager.UnregisterBroadcast<OocChatHistoryRequest>(OocServer.OnServerReceiveOocHistoryRequest);
            }

            _clientOocLog.Clear();
            OocLogVersion++;
        }

        /// <summary>
        /// Client: sends a chat line; the server validates channel access and rate. <paramref name="target"/> is the
        /// player an admin answers on admin help.
        /// </summary>
        public void SendOoc(OocChannel channel, string text, string target = null)
        {
            if (!OocChatRules.TryNormalize(text, out string normalized)) return;
            // A bare /bug opens the bug report dialog; /bug <note> still files from the server.
            if (BugReports.BugCommand.TryParse(normalized, out string bugNote) && bugNote.Length == 0
                && BugReports.BugReportRequests.RequestOpen()) return;
            if (InstanceFinder.ClientManager == null || !InstanceFinder.ClientManager.Started) return;
            InstanceFinder.ClientManager.Broadcast(new OocChatSendMessage { Channel = channel, Text = normalized, Target = target });
        }

        /// <summary>Client: asks for lines newer than the local log (once per connection, after the player record exists).</summary>
        public void RequestOocHistory()
        {
            if (InstanceFinder.ClientManager == null || !InstanceFinder.ClientManager.Started) return;
            InstanceFinder.ClientManager.Broadcast(new OocChatHistoryRequest { AfterId = _clientOocLog.LastId });
        }

        /// <summary>Server: a system line (round state, notices) on a history-keeping channel.</summary>
        public void PostOocSystem(OocChannel channel, string text)
        {
            if (!IsServerInitialized) return;
            OocServer.PostOocSystem(channel, text);
        }

        /// <summary>
        /// Server: an admin's message to one player (a PM), who may not have written first (comms.md §7,
        /// admin-tools.md §3). The player's copy stays in their column until dismissed and bwoinks; the other admins
        /// get a plain copy, so the thread is in front of all of them. History doesn't keep it.
        /// </summary>
        public bool SendAdminMessageTo(NetworkConnection target, string targetCkey, string adminCkey, string text)
        {
            if (!IsServerInitialized) return false;
            return OocServer.SendAdminMessageTo(target, targetCkey, adminCkey, text);
        }

        /// <summary>Server: a system line in one player's OOC chat that nobody else sees and history doesn't keep.</summary>
        public void SendOocNoticeTo(NetworkConnection target, string text)
        {
            if (!IsServerInitialized) return;
            OocServer.SendOocNoticeTo(target, text);
        }

        private void OnClientReceiveOoc(OocChatMessage message, Channel channel)
        {
            if (!_clientOocLog.Add(message)) return;
            OocLogVersion++;
            OocMessageReceived?.Invoke(message);
        }

        /// <summary>
        /// Server: a living admin's dead chat, on or off for the body they're playing (the `deadchat` command).
        /// False when they aren't playing a living body, since then they read it anyway.
        /// </summary>
        public bool TryToggleAdminDeadChat(NetworkConnection conn, string ckey, out bool on)
        {
            on = false;
            if (!IsServerInitialized) return false;
            return OocServer.TryToggleAdminDeadChat(conn, ckey, out on);
        }
    }
}
