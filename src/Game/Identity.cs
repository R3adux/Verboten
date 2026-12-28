using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using UnityEngine;

namespace Verboten.Game
{
    public sealed class Actor
    {
        public Human Human;
        public ulong SteamId;
        public string Name;
        public bool IsConsole;
        public bool Verified;
        public bool IsLocalHost;
        public long Connection;
        public bool ServerAdmin;
        public Action<string> Reply = _ => { };

        public bool HasPosition => Human != null;
        public Vector3 Position => Human != null ? Human.Position : Vector3.zero;

        public static Actor Local()
        {
            var human = GameManager.IsBatchMode ? null : Human.LocalHuman;
            return new Actor
            {
                Human = human,
                SteamId = human != null ? Identity.SteamIdOf(human) : 0,
                Name = human != null ? Identity.NameOf(human) : "Console",
                IsConsole = human == null,
                IsLocalHost = human != null,
                Verified = true,
                Reply = Identity.PrintLocal,
            };
        }

        public static Actor Remote(SenderContext.RemoteIdentity id, Action<string> reply)
        {
            var human = SenderContext.CharacterOf(id.SteamId);
            return new Actor
            {
                Human = human,
                SteamId = id.SteamId,
                Name = human != null ? Identity.NameOf(human) : Verboten.Core.Claim.CleanName(id.Name) ?? "?",
                IsConsole = false,
                Verified = id.Verified,
                Connection = id.Connection,
                Reply = reply,
            };
        }
    }

    public static class Identity
    {
        public const ulong MinSteamId = 76561197960265728UL;

        private static readonly HashSet<ulong> AdminIds = new HashSet<ulong>();
        private static string _adminSource;

        public static bool IsValidSteamId(ulong id) => id >= MinSteamId;

        public static string NameOf(Human human) => Verboten.Core.Claim.CleanName(human?.DisplayName) ?? "?";

        public static string NameOf(Client client) => Verboten.Core.Claim.CleanName(client?.name) ?? "?";

        public static bool IsBody(Human human) => human.State == EntityState.Dead || human.State == EntityState.Decay;

        public static ulong SteamIdOf(Human human)
        {
            if (human == null) return 0;
            var brain = human.OrganBrain;
            if (brain != null && IsValidSteamId(brain.ClientId)) return brain.ClientId;
            if (IsValidSteamId(human.OwnerClientId)) return human.OwnerClientId;
            if (!GameManager.IsBatchMode && human == Human.LocalHuman && IsValidSteamId(NetworkManager.LocalClientId))
                return NetworkManager.LocalClientId;
            return 0;
        }

        public static bool IsAdmin(Actor actor)
        {
            if (actor == null) return false;
            if (actor.IsConsole || actor.IsLocalHost || actor.ServerAdmin) return true;
            return IsProvenAdmin(actor.SteamId);
        }

        public static bool IsProvenAdmin(ulong id)
        {
            if (!IsAdminId(id)) return false;
            var client = Notify.ClientOf(id);
            return client != null && SenderContext.IsProven(client.connectionId, id);
        }

        public static bool IsAdminId(ulong id) => IsValidSteamId(id) && Admins().Contains(id);

        private static HashSet<ulong> Admins()
        {
            string source = Plugin.Settings.AdminSteamIds.Value ?? string.Empty;
            if (source != _adminSource)
            {
                _adminSource = source;
                AdminIds.Clear();
                foreach (var part in source.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    if (ulong.TryParse(part.Trim(), out var parsed) && IsValidSteamId(parsed)) AdminIds.Add(parsed);
            }
            return AdminIds;
        }

        private static volatile HashSet<ulong> _serverAdmins = new HashSet<ulong>();

        public static bool IsServerAdmin(ulong id) => _serverAdmins.Contains(id);

        public static void RefreshServerAdmins()
        {
            var admins = new HashSet<ulong>();
            if (!GameManager.IsBatchMode)
            {
                if (Human.LocalHuman != null && IsValidSteamId(SteamIdOf(Human.LocalHuman))) admins.Add(SteamIdOf(Human.LocalHuman));
                if (IsValidSteamId(NetworkManager.LocalClientId)) admins.Add(NetworkManager.LocalClientId);
            }
            foreach (var id in Admins())
                if (Pins.HasPin(id) || SenderContext.IsVerifiedPlayer(id)) admins.Add(id);
            _serverAdmins = admins;
        }

        public static void ResetServerAdmins() => _serverAdmins = new HashSet<ulong>();

        public static void PrintLocal(string message)
        {
            ConsoleWindow.Print("[Verboten] " + message, ConsoleColor.Yellow, false, false, true);
        }
    }
}
