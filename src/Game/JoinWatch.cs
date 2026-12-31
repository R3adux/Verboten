using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using HarmonyLib;
using UnityEngine;

namespace Verboten.Game
{
    public static class JoinWatch
    {
        private const string Target = "NetworkServer.Handshake";
        private const float CheckEvery = 1f, Patience = 90f;

        private static Queue<Client> _queue;
        private static float _next;
        private static readonly Dictionary<long, string> Reports = new Dictionary<long, string>();
        private static readonly Dictionary<long, (string Step, float Since)> Steps = new Dictionary<long, (string, float)>();

        public static void Register()
        {
            _queue = AccessTools.Field(typeof(NetworkServer), "JoiningClients")?.GetValue(null) as Queue<Client>;
            Hooks.Add(Hooks.Kind.Feature, "Let nobody who gets stuck while joining hold everyone up", Target,
                () => _queue == null ? null : AccessTools.Method(typeof(NetworkServer), "Handshake", new[] { typeof(NetworkMessages.Handshake) }),
                typeof(JoinWatch), prefix: nameof(HandshakePrefix));
        }

        public static void Reset()
        {
            Reports.Clear();
            Steps.Clear();
        }

        private static void HandshakePrefix(NetworkMessages.Handshake __0)
        {
            if (__0 != null) Reports[__0.ConnectionId] = $"{__0.LoadingState} {__0.LoadingProgress}";
        }

        public static void Tick()
        {
            float now = Time.unscaledTime;
            if (now < _next) return;
            _next = now + CheckEvery;
            if (!NetworkManager.IsServer || !NetworkBase.IsPaused || !Hooks.IsInstalled(Target))
            {
                Reset();
                return;
            }

            if (_queue.Count > 0)
            {
                var first = _queue.Peek();
                if (first.state != ClientState.Disconnected && !NetworkBase.Clients.Contains(first))
                {
                    first.SetState(ClientState.Disconnected);
                    Plugin.Log.LogInfo($"{first.ToStringNameAndId()} left while waiting to join, so the next one is let in.");
                }
            }
            foreach (var client in new List<Client>(NetworkBase.Clients))
            {
                if (client.state != ClientState.Receiving && client.state != ClientState.Connected && client.state != ClientState.WaitingForCharacter) continue;
                Reports.TryGetValue(client.connectionId, out string report);
                string step = $"{client.state} {client.bytesSent} {report}";
                if (!Steps.TryGetValue(client.connectionId, out var last) || last.Step != step)
                {
                    Steps[client.connectionId] = (step, now);
                    continue;
                }
                if (now - last.Since < Patience) continue;
                Steps[client.connectionId] = (step, now);
                Plugin.Log.LogWarning($"{client.ToStringNameAndId()} got stuck while joining ({client.state}, no progress for {Patience:0} s) and is disconnected, so the game goes on for everyone else.");
                SenderContext.RemoveFromServer(client, L.T("join.stuck"));
            }
        }
    }
}
