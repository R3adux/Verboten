using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using HarmonyLib;
using UnityEngine;

namespace Verboten.Game
{
    public static class RemoteChat
    {
        public const string SystemName = "Verboten";
        private const float CommandEvery = 1f;
        private static readonly Dictionary<ulong, float> LastCommand = new Dictionary<ulong, float>();

        public static void Register()
        {
            Hooks.Add(Hooks.Kind.Protection, "'/claim' from other players (verified sender)", "ChatMessage.Process",
                () => AccessTools.Method(typeof(ChatMessage), "Process", new[] { typeof(long) }),
                typeof(RemoteChat), prefix: nameof(ProcessPrefix));
        }

        private static bool ProcessPrefix(ChatMessage __instance)
        {
            try
            {
                if (!NetworkManager.IsServer) return true;

                bool known = SenderContext.TryGetSender(out var sender);
                if (Commands.IsChatCommand(__instance.ChatText))
                {
                    if (!known)
                    {
                        Plugin.Log.LogWarning("Ignored '/claim' from a sender that could not be verified " +
                                              $"(origin {SenderContext.CurrentOrigin}, connection {SenderContext.CurrentConnection}).");
                        return false;
                    }
                    var client = Client.Find(sender.Connection);
                    float now = Time.unscaledTime;
                    if (LastCommand.TryGetValue(sender.SteamId, out float last) && now - last < CommandEvery)
                    {
                        SendPrivate(client, L.T("chat.slow"));
                        return false;
                    }
                    LastCommand[sender.SteamId] = now;
                    var actor = Actor.Remote(sender, text => SendPrivate(client, text));
                    Commands.Execute(actor, Commands.ArgsFromChat(__instance.ChatText));
                    return false;
                }

                __instance.ChatText = Verboten.Core.Claim.OneLine(__instance.ChatText);
                if (known) CorrectSender(__instance, sender);
                else
                {
                    __instance.DisplayName = Verboten.Core.Claim.CleanName(__instance.DisplayName) ?? "?";
                    if (LooksLikeSystem(__instance.DisplayName)) __instance.DisplayName += " " + L.T("chat.player_suffix");
                }
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Remote chat handling failed: {ex}");
                return !Commands.IsChatCommand(__instance?.ChatText);
            }
        }

        private static void CorrectSender(ChatMessage msg, SenderContext.RemoteIdentity sender)
        {
            var human = SenderContext.CharacterOf(sender.SteamId);
            long humanId = human != null ? human.ReferenceId : -1L;
            string name = human != null ? Identity.NameOf(human) : sender.Name;
            if (LooksLikeSystem(name)) name = (name ?? "").Trim() + " " + L.T("chat.player_suffix");
            if (msg.HumanId != humanId || msg.DisplayName != name)
            {
                if (msg.HumanId != humanId)
                    Plugin.Log.LogWarning($"Chat from {sender.Name} ({sender.SteamId}) claimed to be " +
                                          $"'{Verboten.Core.Claim.CleanName(msg.DisplayName) ?? "?"}' – corrected.");
                msg.HumanId = humanId;
                msg.DisplayName = name;
            }
        }

        private static bool LooksLikeSystem(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            var letters = new System.Text.StringBuilder();
            foreach (char c in name)
                if (char.IsLetterOrDigit(c)) letters.Append(char.ToLowerInvariant(c));
            return letters.ToString() == SystemName.ToLowerInvariant();
        }

        public static void Reset() => LastCommand.Clear();

        public static void SendPrivate(Client client, string text)
        {
            if (client == null || string.IsNullOrEmpty(text)) return;
            try
            {
                NetworkServer.SendToClient(new ChatMessage
                {
                    HumanId = -1L,
                    DisplayName = SystemName,
                    ChatText = text,
                }, NetworkChannel.GeneralTraffic, client);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Could not send a message to {Identity.NameOf(client)}: {ex.Message}");
            }
        }
    }
}
