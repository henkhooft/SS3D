using FishNet.Transporting;
using System;
using System.Collections.Generic;
using FishNet;
using FishNet.Connection;
using SS3D.Core;
using SS3D.Permissions;
using SS3D.Systems.Entities;
using SS3D.Systems.Entities.Observing;
using SS3D.Systems.PlayerControl;
using UnityEngine;

namespace SS3D.Systems.Comms
{
    /// <summary>
    /// Server side of OOC / LOOC / Admin / dead chat / admin help (comms.md §7): owns the bounded OOC and Admin
    /// history, the rate limiter, the admins' dead chat toggles and the message ids, and routes each line to its
    /// recipients. <see cref="CommsSubSystem"/> owns the broadcasts and the public API and delegates here; it checks
    /// that the server is running before every call.
    /// </summary>
    internal sealed class OocChatServer
    {
        internal const int OocHistoryCapacity = 200;

        private readonly CommsSubSystem _host;
        private readonly CommsServerLog _serverLog;

        private readonly OocChatHistory _serverOocHistory = new(OocHistoryCapacity);
        private readonly OocChatHistory _serverAdminHistory = new(OocHistoryCapacity);
        private readonly OocRateLimiter _oocRateLimiter = new();
        private readonly AdminDeadChat _adminDeadChat = new();
        private long _nextOocId;

        internal OocChatServer(CommsSubSystem host, CommsServerLog serverLog)
        {
            _host = host;
            _serverLog = serverLog;
        }

        /// <summary>Body of <see cref="CommsSubSystem.PostOocSystem"/>.</summary>
        internal void PostOocSystem(OocChannel channel, string text)
        {
            if (!OocChatRules.KeepsHistory(channel) || !OocChatRules.TryNormalize(text, out text)) return;
            DispatchOoc(NewOocMessage(channel, "", ServerRoleTypes.None, text, true));
        }

        /// <summary>Body of <see cref="CommsSubSystem.SendAdminMessageTo"/>.</summary>
        internal bool SendAdminMessageTo(NetworkConnection target, string targetCkey, string adminCkey, string text)
        {
            if (target == null || !target.IsActive || !OocChatRules.TryNormalize(text, out text)) return false;
            OocChatMessage message = NewOocMessage(OocChannel.Help, adminCkey, GetRole(adminCkey), text, false);
            message.Recipient = targetCkey;
            _serverLog.Append($"[PM] [{adminCkey} -> {targetCkey}] {text}");
            HashSet<NetworkConnection> admins = AdminConnections();
            admins.Remove(target);
            InstanceFinder.ServerManager.Broadcast(admins, message);
            message.Persistent = true;
            InstanceFinder.ServerManager.Broadcast(target, message);
            return true;
        }

        /// <summary>Body of <see cref="CommsSubSystem.SendOocNoticeTo"/>.</summary>
        internal void SendOocNoticeTo(NetworkConnection target, string text)
        {
            if (target == null || !target.IsActive || !OocChatRules.TryNormalize(text, out text)) return;
            SendOocNotice(target, OocChannel.Ooc, text);
        }

        internal void OnServerReceiveOocSend(NetworkConnection conn, OocChatSendMessage request, Channel channel)
        {
            if (!OocChatRules.IsValidChannel(request.Channel)) return;
            if (!OocChatRules.TryNormalize(request.Text, out string text)) return;
            if (!SubSystems.TryGet(out PlayerSubSystem players)) return;
            string ckey = players.GetCkey(conn);
            if (string.IsNullOrEmpty(ckey)) return;

            ServerRoleTypes role = GetRole(ckey);
            OocRefusal refusal = OocChatRules.CanPost(request.Channel, role, _host.OocMuted, IsDead(conn, players), ReadsDeadChat(conn, players));
            if (refusal != OocRefusal.None)
            {
                string notice = refusal == OocRefusal.NotDead && role >= ServerRoleTypes.Administrator
                    ? OocChatRules.AdminDeadChatOffNotice
                    : OocChatRules.RefusalNotice(refusal);
                if (notice != null) SendOocNotice(conn, request.Channel, notice);
                return;
            }

            if (!_oocRateLimiter.TryConsume(ckey, Time.unscaledTime))
            {
                SendOocNotice(conn, request.Channel, "You are sending messages too quickly.");
                return;
            }

            // Chat command: /bug <note> goes to the server's bug report file, not to chat.
            if (BugReports.BugCommand.TryParse(text, out string bugNote))
            {
                SendOocNotice(conn, request.Channel, BugReports.BugReportRequests.FileChatNote(conn, ckey, bugNote));
                return;
            }

            if (request.Channel == OocChannel.Help)
            {
                SendHelp(conn, players, ckey, role, text, request.Target);
                return;
            }

            if (request.Channel == OocChannel.Looc)
            {
                SendLooc(conn, ckey, role, text);
                return;
            }

            if (request.Channel == OocChannel.Dead)
            {
                SendDead(conn, players, ckey, role, text);
                return;
            }

            DispatchOoc(NewOocMessage(request.Channel, ckey, role, text, false));
        }

        internal void OnServerReceiveOocHistoryRequest(NetworkConnection conn, OocChatHistoryRequest request, Channel channel)
        {
            if (!SubSystems.TryGet(out PlayerSubSystem players)) return;
            string ckey = players.GetCkey(conn);
            if (string.IsNullOrEmpty(ckey)) return;

            List<OocChatMessage> replay = new();
            foreach (OocChatMessage message in _serverOocHistory.Messages)
                if (message.Id > request.AfterId) replay.Add(message);
            if (GetRole(ckey) >= ServerRoleTypes.Administrator)
                foreach (OocChatMessage message in _serverAdminHistory.Messages)
                    if (message.Id > request.AfterId) replay.Add(message);

            replay.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (OocChatMessage message in replay)
            {
                OocChatMessage copy = message; // a struct: the kept line stays unmarked
                copy.Replay = true;
                InstanceFinder.ServerManager.Broadcast(conn, copy);
            }
        }

        private void SendLooc(NetworkConnection conn, string ckey, ServerRoleTypes role, string text)
        {
            if (!SubSystems.TryGet(out EntitySubSystem entities) || !entities.TryGetSpawnedEntity(conn, out Entity sender))
            {
                SendOocNotice(conn, OocChannel.Looc, "LOOC reaches players near your character; join the round first.");
                return;
            }

            HashSet<NetworkConnection> recipients = new() { conn };
            Vector3 origin = sender.transform.position;
            foreach (NetworkConnection client in InstanceFinder.ServerManager.Clients.Values)
            {
                if (entities.TryGetSpawnedEntity(client, out Entity listener)
                    && Vector3.Distance(listener.transform.position, origin) <= OocChatRules.LoocRange)
                    recipients.Add(client);
            }

            OocChatMessage message = NewOocMessage(OocChannel.Looc, ckey, role, text, false);
            message.Character = sender.Mind != null ? sender.Mind.CharacterName.Value : string.Empty; // not DisplayName: that falls back to the account
            AppendOocLog(message);
            InstanceFinder.ServerManager.Broadcast(recipients, message);
        }

        /// <summary>
        /// Dead chat reaches ghosts, observers and admins; a living admin only if they turned it on for that body
        /// (<see cref="CommsSubSystem.TryToggleAdminDeadChat"/>, owner, 2026-12-01). It keeps no
        /// history, so it can't be replayed to the living. Lines carry the character the sender joined as: the mind
        /// moves to the ghost at death, so it still has the name.
        /// </summary>
        private void SendDead(NetworkConnection conn, PlayerSubSystem players, string ckey, ServerRoleTypes role, string text)
        {
            HashSet<NetworkConnection> recipients = new();
            foreach (NetworkConnection client in InstanceFinder.ServerManager.Clients.Values)
                if (ReadsDeadChat(client, players)) recipients.Add(client);

            OocChatMessage message = NewOocMessage(OocChannel.Dead, ckey, role, text, false);
            message.Character = CharacterOf(conn);
            AppendOocLog(message);
            InstanceFinder.ServerManager.Broadcast(recipients, message);
        }

        /// <summary>
        /// Admin help (admin-tools.md §3): a player's line goes to every online admin and back to them; an admin's
        /// answer goes to the one player named, as a PM. Never muted, never kept in history.
        /// </summary>
        private void SendHelp(NetworkConnection conn, PlayerSubSystem players, string ckey, ServerRoleTypes role, string text, string target)
        {
            if (role >= ServerRoleTypes.Administrator)
            {
                Player player = string.IsNullOrEmpty(target) ? null : players.GetPlayer(target);
                if (player == null || player.Owner == null || !player.Owner.IsActive)
                {
                    SendOocNotice(conn, OocChannel.Help, string.IsNullOrEmpty(target)
                        ? "Answer a player with /pm <ckey> <message>, or click their AHELP line."
                        : $"No connected player '{target}'.");
                    return;
                }

                SendAdminMessageTo(player.Owner, target, ckey, text);
                return;
            }

            HashSet<NetworkConnection> recipients = AdminConnections();
            bool anyAdmin = recipients.Count > 0;
            recipients.Add(conn);
            OocChatMessage message = NewOocMessage(OocChannel.Help, ckey, role, text, false);
            AppendOocLog(message);
            InstanceFinder.ServerManager.Broadcast(recipients, message);
            if (!anyAdmin) SendOocNotice(conn, OocChannel.Help, "No admins are online right now; your message is in the server log.");
        }

        private HashSet<NetworkConnection> AdminConnections()
        {
            HashSet<NetworkConnection> admins = new();
            if (SubSystems.TryGet(out PlayerSubSystem players))
                foreach (NetworkConnection client in InstanceFinder.ServerManager.Clients.Values)
                    if (GetRole(players.GetCkey(client)) >= ServerRoleTypes.Administrator) admins.Add(client);
            return admins;
        }

        /// <summary>Body of <see cref="CommsSubSystem.TryToggleAdminDeadChat"/>.</summary>
        internal bool TryToggleAdminDeadChat(NetworkConnection conn, string ckey, out bool on)
        {
            on = false;
            if (!SubSystems.TryGet(out PlayerSubSystem players) || IsDead(conn, players) || !TryGetLivingBody(conn, out Entity body)) return false;
            on = _adminDeadChat.Toggle(ckey, body);
            return true;
        }

        private bool ReadsDeadChat(NetworkConnection conn, PlayerSubSystem players)
        {
            string ckey = players.GetCkey(conn);
            bool playing = TryGetLivingBody(conn, out Entity body);
            return OocChatRules.ReadsDeadChat(IsDead(conn, players), GetRole(ckey) >= ServerRoleTypes.Administrator, playing, playing && _adminDeadChat.IsOn(ckey, body));
        }

        private static bool TryGetLivingBody(NetworkConnection conn, out Entity body)
        {
            body = null;
            return SubSystems.TryGet(out EntitySubSystem entities) && entities.TryGetSpawnedEntity(conn, out body) && body != null;
        }

        /// <summary>The character name on the mind of whatever the connection controls (a body or a ghost); empty if none.</summary>
        private static string CharacterOf(NetworkConnection conn)
        {
            foreach (FishNet.Object.NetworkObject nob in conn.Objects)
                if (nob != null && nob.TryGetComponent(out Entity entity) && entity.Mind != null && !string.IsNullOrEmpty(entity.Mind.CharacterName.Value))
                    return entity.Mind.CharacterName.Value;
            return string.Empty;
        }

        /// <summary>A ghost, or a player observing the round: who may read and write dead chat.</summary>
        private static bool IsDead(NetworkConnection conn, PlayerSubSystem players)
        {
            if (GhostObserverCondition.ConnectionIsGhost(conn)) return true;
            return SubSystems.TryGet(out EntitySubSystem entities) && entities.IsObserver(players.GetPlayer(conn));
        }

        private void DispatchOoc(OocChatMessage message)
        {
            AppendOocLog(message);
            if (message.Channel == OocChannel.Admin)
            {
                _serverAdminHistory.Add(message);
                InstanceFinder.ServerManager.Broadcast(AdminConnections(), message);
                return;
            }

            _serverOocHistory.Add(message);
            InstanceFinder.ServerManager.Broadcast(message);
        }

        private void SendOocNotice(NetworkConnection conn, OocChannel channel, string text)
        {
            InstanceFinder.ServerManager.Broadcast(conn, NewOocMessage(channel, "", ServerRoleTypes.None, text, true));
        }

        private OocChatMessage NewOocMessage(OocChannel channel, string sender, ServerRoleTypes role, string text, bool system) => new()
        {
            Id = ++_nextOocId,
            Channel = channel,
            Sender = sender,
            SenderRole = role,
            Text = text,
            UnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            IsSystem = system,
        };

        private static ServerRoleTypes GetRole(string ckey)
        {
            return !string.IsNullOrEmpty(ckey) && SubSystems.TryGet(out PermissionSubSystem permissions)
                && permissions.TryGetUserRole(ckey, out ServerRoleTypes role) ? role : ServerRoleTypes.None;
        }

        private void AppendOocLog(OocChatMessage message)
        {
            _serverLog.Append($"[{message.Channel.ToString().ToUpperInvariant()}] [{(message.IsSystem ? "System" : message.Sender)}] {message.Text}");
        }
    }
}
