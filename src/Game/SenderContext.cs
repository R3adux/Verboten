using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class SenderContext
    {
        public enum Origin
        {
            Local,
            Network,
            Deferred,
        }

        public sealed class RemoteIdentity
        {
            public long Connection;
            public ulong SteamId;
            public string Name;
            public ConnectionMethod Method;
            public bool Verified;
        }

        [ThreadStatic] private static Origin _origin;
        [ThreadStatic] private static long _connection;

        private static Action<long, int> _handleGeneralTraffic;
        private static readonly Dictionary<long, ConnectionMethod> Observed = new Dictionary<long, ConnectionMethod>();
        private static readonly Dictionary<long, RemoteIdentity> Identities = new Dictionary<long, RemoteIdentity>();
        private static readonly List<KeyValuePair<float, Action>> Delayed = new List<KeyValuePair<float, Action>>();

        public static Origin CurrentOrigin => _origin;
        public static long CurrentConnection => _connection;

        public static bool Ready =>
            _handleGeneralTraffic != null
            && Hooks.IsInstalled(TargetReceive)
            && Hooks.IsInstalled(TargetConnected)
            && Hooks.IsInstalled(TargetVerify);

        private const float CloseDelay = 0.5f, SignOffDelay = 2f;
        private const string TargetReceive = "NetworkManager.ReceiveEvents";
        private const string TargetConnected = "NetworkManager.PlayerConnected";
        private const string TargetVerify = "NetworkServer.VerifyConnection";

        public static void Register()
        {
            var t = typeof(SenderContext);
            var handle = AccessTools.Method(typeof(NetworkManager), "HandleGeneralTraffic", new[] { typeof(long), typeof(int) });
            if (handle != null)
                _handleGeneralTraffic = AccessTools.MethodDelegate<Action<long, int>>(handle);

            Hooks.Add(Hooks.Kind.Protection, "Know who sends each network message", TargetReceive,
                () => handle == null ? null : AccessTools.Method(typeof(NetworkManager), "ReceiveEvents"),
                t, transpiler: nameof(ReceiveEventsTranspiler));
            Hooks.Add(Hooks.Kind.Protection, "Track connections opened by the server", TargetConnected,
                () => AccessTools.Method(typeof(NetworkManager), "PlayerConnected", new[] { typeof(long), typeof(ConnectionMethod) }),
                t, prefix: nameof(PlayerConnectedPrefix));
            Hooks.Add(Hooks.Kind.Protection, "Track closed connections", "NetworkManager.PlayerDisconnected",
                () => AccessTools.Method(typeof(NetworkManager), "PlayerDisconnected", new[] { typeof(long) }),
                t, prefix: nameof(ConnectionGonePrefix));
            Hooks.Add(Hooks.Kind.Protection, "Track removed players and tell the others", "NetworkServer.ClientDisconnected",
                () => AccessTools.Method(typeof(NetworkServer), "ClientDisconnected", new[] { typeof(long) }),
                t, prefix: nameof(ClientGonePrefix));
            Hooks.Add(Hooks.Kind.Protection, "Check SteamID and connection when a player joins", TargetVerify,
                () => AccessTools.Method(typeof(NetworkServer), "VerifyConnection", new[] { typeof(long), typeof(NetworkMessages.VerifyPlayer) }),
                t, prefix: nameof(VerifyConnectionPrefix));
            Hooks.Add(Hooks.Kind.Protection, "Mark queued messages as unknown sender", "DeferredMessageQueue.Drain",
                () => AccessTools.Method(typeof(DeferredMessageQueue), "Drain"),
                t, prefix: nameof(DrainPrefix), finalizer: nameof(DrainFinalizer));
        }

        public static bool TryGetSender(out RemoteIdentity identity)
        {
            identity = null;
            if (_origin != Origin.Network || !Ready) return false;
            if (!Identities.TryGetValue(_connection, out var id)) return false;
            var client = Client.Find(_connection);
            if (client == null || client.IsHost || client.ClientId != id.SteamId) return false;
            identity = id;
            return true;
        }

        public static bool IsVerifiedConnection(long connection, ulong steamId) =>
            Ready && Identities.TryGetValue(connection, out var id) && id.Verified && id.SteamId == steamId;

        public static bool IsProven(long connection, ulong steamId) =>
            Ready && Identities.TryGetValue(connection, out var id) && id.SteamId == steamId &&
            (id.Verified || (Pins.HasPin(steamId) && !Pins.IsLockedConnection(connection)));

        public static bool IsVerifiedPlayer(ulong steamId)
        {
            if (!Ready) return false;
            foreach (var id in Identities.Values)
                if (id.Verified && id.SteamId == steamId) return true;
            return false;
        }

        public static Human CharacterOf(ulong steamId)
        {
            Human best = null;
            int bestRank = -1;
            foreach (var h in Human.AllHumans)
            {
                if (h == null || Identity.SteamIdOf(h) != steamId) continue;
                int rank = Identity.IsBody(h) ? 0 : 3;
                if (h.OrganBrain != null) rank += h.OrganBrain.ClientId == steamId ? 2 : 1;
                if (rank <= bestRank) continue;
                best = h;
                bestRank = rank;
            }
            return best;
        }

        public static void Reset()
        {
            Observed.Clear();
            Identities.Clear();
            Delayed.Clear();
        }

        public static void Later(float seconds, Action action) =>
            Delayed.Add(new KeyValuePair<float, Action>(Time.unscaledTime + seconds, action));

        public static void Tick()
        {
            if (Delayed.Count == 0) return;
            float now = Time.unscaledTime;
            for (int i = Delayed.Count - 1; i >= 0; i--)
            {
                if (Delayed[i].Key > now) continue;
                var action = Delayed[i].Value;
                Delayed.RemoveAt(i);
                try { action(); }
                catch (Exception ex) { Plugin.Log.LogWarning($"Delayed action failed: {ex.Message}"); }
            }
        }

        private static IEnumerable<CodeInstruction> ReceiveEventsTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var list = new List<CodeInstruction>(instructions);
            var ops = new List<IlOp>(list.Count);
            foreach (var ci in list)
            {
                ops.Add(new IlOp
                {
                    OpCode = ci.opcode.Name,
                    CallTarget = ci.operand is MethodBase m ? $"{m.DeclaringType?.Name}.{m.Name}" : null,
                    Local = ci.IsLdloc() ? SenderPattern.LocalIndexOf(ci.opcode.Name, OperandIndex(ci.operand)) : -1,
                });
            }

            var found = SenderPattern.Find(ops);
            if (!found.Ok) throw new Hooks.PatternException("ReceiveEvents changed: " + found.Error);

            var locals = __originalMethod.GetMethodBody()?.LocalVariables;
            if (locals == null || found.SenderLocal >= locals.Count || locals[found.SenderLocal].LocalType != typeof(long))
                throw new Hooks.PatternException("ReceiveEvents changed: sender variable is not a long");

            var wrapper = AccessTools.Method(typeof(SenderContext), nameof(HandleGeneralTrafficWithSender));
            var loadSender = list[found.SenderLoadIndex];
            for (int k = found.HandleCalls.Count - 1; k >= 0; k--)
            {
                int i = found.HandleCalls[k];
                if (list[i].labels.Count > 0 || list[i].blocks.Count > 0)
                    throw new Hooks.PatternException("ReceiveEvents changed: jump or exception block at the HandleGeneralTraffic call");
                list[i] = new CodeInstruction(OpCodes.Call, wrapper);
                list.Insert(i, new CodeInstruction(loadSender.opcode, loadSender.operand));
            }
            return list;
        }

        private static object OperandIndex(object operand)
        {
            switch (operand)
            {
                case LocalVariableInfo info: return info.LocalIndex;
                case byte b: return (int)b;
                case sbyte sb: return (int)sb;
                case short s: return (int)s;
                case ushort us: return (int)us;
                case int i: return i;
                default: return null;
            }
        }

        public static void HandleGeneralTrafficWithSender(long hostId, int size, long sender)
        {
            var previousOrigin = _origin;
            long previousConnection = _connection;
            _origin = Origin.Network;
            _connection = sender;
            try
            {
                _handleGeneralTraffic(hostId, size);
            }
            finally
            {
                _origin = previousOrigin;
                _connection = previousConnection;
            }
        }

        private static void PlayerConnectedPrefix(long __0, ConnectionMethod __1)
        {
            if (NetworkManager.NetworkRole == NetworkRole.Server) Observed[__0] = __1;
        }

        private static void ConnectionGonePrefix(long __0)
        {
            Observed.Remove(__0);
            Identities.Remove(__0);
            Pins.Forget(__0);
        }

        private static void ClientGonePrefix(long __0)
        {
            bool open = Observed.TryGetValue(__0, out var method);
            ConnectionGonePrefix(__0);
            var client = Client.Find(__0);
            if (client == null || client.IsHost || __0 == 0 || client.handshake == HandshakeType.Disconnecting) return;
            if (open && method == ConnectionMethod.RocketNet)
                Later(CloseDelay, () => { if (!Observed.ContainsKey(__0)) NetworkManager.CloseConnectionServer(__0, method); });
            Later(SignOffDelay, () => SignOff(client));
        }

        private static void SignOff(Client client)
        {
            if (!NetworkManager.IsServer || Client.Find(client.ClientId) != null) return;
            NetworkServer.SendToClients(new NetworkMessages.Handshake
            {
                ConnectionId = client.connectionId,
                ClientId = client.ClientId,
                Username = client.name,
                HandshakeState = HandshakeType.Disconnecting,
            });
        }

        private static void DrainPrefix(out Origin __state)
        {
            __state = _origin;
            _origin = Origin.Deferred;
        }

        private static Exception DrainFinalizer(Exception __exception, Origin __state)
        {
            _origin = __state;
            return __exception;
        }

        private static bool VerifyConnectionPrefix(long __0, NetworkMessages.VerifyPlayer __1)
        {
            try
            {
                var msg = __1;
                string name = Verboten.Core.Claim.CleanName(msg?.Name) ?? "?";
                if (!NetworkManager.IsServer || msg == null) return true;
                if (_origin != Origin.Network)
                {
                    Plugin.Log.LogWarning($"Cannot verify joining player {name} ({msg.ClientId}): sender unknown.");
                    return true;
                }

                long sender = _connection;
                if (Client.Find(sender) is Client already)
                {
                    Plugin.Log.LogInfo($"{already.ToStringNameAndId()} is in already; a second sign-in over the same connection as '{name}' ({msg.ClientId}) was ignored.");
                    return false;
                }
                string problem = Check(sender, msg, out var method, out string forPlayer);
                if (problem != null)
                {
                    Plugin.Log.LogWarning($"Rejected join of '{name}' (claims {msg.ClientId}) from connection {sender}: {problem}");
                    Reject(__0, sender, method, msg, forPlayer ?? L.T("join.rejected", ("reason", problem)));
                    return false;
                }

                var identity = new RemoteIdentity
                {
                    Connection = sender,
                    SteamId = msg.ClientId,
                    Name = name,
                    Method = method,
                    Verified = method == ConnectionMethod.FacepunchSteamP2P,
                };
                Identities[sender] = identity;
                Plugin.Log.LogInfo($"Player '{name}' ({msg.ClientId}) joins via {method}" +
                                   (identity.Verified ? ", SteamID confirmed by Steam." : ", SteamID not verifiable (IP connection)."));
                if (!identity.Verified) Pins.OnIpJoin(identity);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Join check failed: {ex}");
                return true;
            }
        }

        private static string Check(long sender, NetworkMessages.VerifyPlayer msg, out ConnectionMethod method, out string forPlayer)
        {
            forPlayer = null;
            method = msg.ClientConnectionMethod;
            if (!Observed.TryGetValue(sender, out method))
            {
                method = msg.ClientConnectionMethod;
                return "the server never opened this connection";
            }
            if (msg.OwnerConnectionId != sender)
                return $"claims connection {msg.OwnerConnectionId}, but sends from {sender}";
            if (msg.ClientConnectionMethod != method)
                return $"claims {msg.ClientConnectionMethod}, but connected via {method}";
            if (!Identity.IsValidSteamId(msg.ClientId))
                return "invalid SteamID";
            if (method == ConnectionMethod.FacepunchSteamP2P && msg.ClientId != unchecked((ulong)sender))
                return $"claims SteamID {msg.ClientId}, but Steam reports {unchecked((ulong)sender)}";
            if (NetworkManager.HostClient != null && NetworkManager.HostClient.ClientId == msg.ClientId)
            {
                forPlayer = L.T("join.host_id");
                return "uses the host's SteamID";
            }
            foreach (var other in NetworkBase.Clients)
                if (other != null && other.ClientId == msg.ClientId && other.connectionId != sender)
                {
                    forPlayer = L.T("join.already_connected");
                    return "this SteamID is already connected";
                }
            return null;
        }

        public static void RemoveFromServer(Client client, string message)
        {
            if (client == null || client.IsHost) return;
            try
            {
                NetworkServer.SendToClient(new NetworkMessages.Handshake
                {
                    HandshakeState = HandshakeType.Rejected,
                    Message = message,
                }, NetworkChannel.GeneralTraffic, client);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Could not tell {Identity.NameOf(client)} why they were removed: {ex.Message}");
            }
            long connection = client.connectionId;
            var method = client.connectionMethod;
            Later(0.5f, () =>
            {
                try { NetworkManager.CloseConnectionServer(connection, method); }
                catch (Exception ex) { Plugin.Log.LogWarning($"Could not close the connection of {Identity.NameOf(client)}: {ex.Message}"); }
                try { client.Disconnect(); }
                catch (Exception ex) { Plugin.Log.LogWarning($"Could not disconnect {Identity.NameOf(client)}: {ex.Message}"); }
            });
        }

        private static void Reject(long hostId, long sender, ConnectionMethod method, NetworkMessages.VerifyPlayer msg, string message)
        {
            try
            {
                var client = new Client(hostId, sender, msg.ClientId, msg.Name, method);
                NetworkServer.SendToClient(new NetworkMessages.Handshake
                {
                    HandshakeState = HandshakeType.Rejected,
                    Message = message,
                }, NetworkChannel.GeneralTraffic, client);
                Delayed.Add(new KeyValuePair<float, Action>(Time.unscaledTime + 0.5f,
                    () => NetworkManager.CloseConnectionServer(sender, method)));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Could not notify the rejected player: {ex.Message}");
                NetworkManager.CloseConnectionServer(sender, method);
            }
        }
    }
}
