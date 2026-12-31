using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Anchor
    {
        private const string AnchorName = "autolathe";
        private static bool _validated;

        public static void Register()
        {
            var t = typeof(Anchor);
            Hooks.Add(Hooks.Kind.Feature, "Claim by building an autolathe", "Structure.SetStructureData",
                () => AccessTools.Method(typeof(Structure), "SetStructureData",
                    new[] { typeof(Quaternion), typeof(ulong), typeof(Grid3), typeof(int) }),
                t, postfix: nameof(StructureCreatedPostfix));
            Hooks.Add(Hooks.Kind.Feature, "Shrink a claim when something in it is removed; hand over or end it with its autolathe", "OnServer.Destroy",
                () => AccessTools.Method(typeof(OnServer), "Destroy", new[] { typeof(Thing) }),
                t, prefix: nameof(DestroyPrefix));
        }

        public static bool IsAnchor(Thing thing) => thing is Autolathe;

        private static bool InWorld =>
            GameManager.RunSimulation &&
            (GameManager.GameState == GameState.Running || GameManager.GameState == GameState.Paused);

        private static void StructureCreatedPostfix(Structure __instance, ulong __1)
        {
            try
            {
                if (!InWorld || __instance == null) return;
                if (!TryGetBuilder(__1, out ulong builder, out string name)) return;
                if (IsAnchor(__instance))
                {
                    if (Pins.IsLocked(builder)) WaitForPin(builder, __instance.ReferenceId);
                    else AnchorBuilt(__instance, builder, name);
                    return;
                }
                if (Pins.IsLocked(builder)) return;
                var p = __instance.Position;
                ClaimActions.FollowBase(builder, p);
                ForCommunity(__instance, builder, p);
                BuildGuide.OnBuilt(builder, p);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Creating a claim for a new {AnchorName} failed: {ex}");
            }
        }

        private static void AnchorBuilt(Structure anchor, ulong builder, string name)
        {
            var p = anchor.Position;
            var index = Plugin.Store.Index;
            var inside = index.At(p.x, p.z);
            if (inside != null)
            {
                if (inside.IsOurs(builder))
                    Notify.Chat(builder, L.T("anchor.backup", ("anchor", L.Anchor), ("claim", inside.DisplayName)));
                ClaimActions.FollowBase(builder, p);
                ForCommunity(anchor, builder, p);
                return;
            }
            bool open = index.AbandonedAt(p.x, p.z) == null;
            if (open && ClaimActions.FollowBase(builder, p, hint: false, ownOnly: true)) { ForCommunity(anchor, builder, p); Backup(builder, p); return; }
            var result = ClaimActions.CanFound(builder) ? ClaimActions.CreateFromAnchor(builder, name, p, anchor.ReferenceId) : null;
            if (result == null || !result.Success)
            {
                if (open && ClaimActions.FollowBase(builder, p, hint: false)) { ForCommunity(anchor, builder, p); Backup(builder, p); return; }
                if (result == null) { Notify.Chat(builder, L.T("eval.limit", ("max", ClaimActions.MaxClaims))); return; }
                Plugin.Log.LogInfo($"{AnchorName} built by {name} ({builder}): {result.Message}");
                if (result.Ask != 0)
                {
                    Agreement.Wait(anchor, result.Ask);
                    Notify.Popup(builder, L.T("shared.asked", ("anchor", L.Anchor), ("player", World.NameOf(result.Ask))));
                    return;
                }
                Notify.Popup(builder, Texts.Refused(result.Message, result.Hint));
                BorderDisplay.ShowNear(builder);
                return;
            }
            Announce(builder, name, result);
        }

        public static void Announce(ulong owner, string name, ClaimActions.Result result)
        {
            Plugin.Log.LogInfo($"{AnchorName} built by {name} ({owner}): {result.Message}" +
                               (result.Claim.Builders.Count > 0 ? $" Built together with {Texts.Names(result.Claim.Builders)}." : ""));
            Notify.PopupOrLater(owner, Texts.Created(result, Texts.PinTipFor(owner)));
            if (Notify.IsHere(owner)) BorderDisplay.ShowClaim(owner, result.Claim);
        }

        private static readonly Dictionary<ulong, List<long>> WaitingForPin = new Dictionary<ulong, List<long>>();

        private static void WaitForPin(ulong builder, long anchorId)
        {
            if (!WaitingForPin.TryGetValue(builder, out var ids)) WaitingForPin[builder] = ids = new List<long>();
            ids.Add(anchorId);
            Notify.Chat(builder, L.T("anchor.pin", ("anchor", L.Anchor)));
        }

        public static void AfterPin(ulong builder, string name)
        {
            if (!WaitingForPin.TryGetValue(builder, out var ids)) return;
            WaitingForPin.Remove(builder);
            foreach (long id in ids)
                if (Thing.Find(id) is Structure s && IsAnchor(s) && !s.BeingDestroyed && s.OwnerClientId == builder) AnchorBuilt(s, builder, name);
        }

        private static void ForCommunity(Structure s, ulong builder, Vector3 p)
        {
            var home = Plugin.Store.Index.At(p.x, p.z);
            if (home == null || !home.IsServerOwned || home.RoleOf(builder) != Role.Owner) return;
            s.OwnerClientId = Claim.ServerOwner;
        }

        private static void Backup(ulong builder, Vector3 p)
        {
            var home = Plugin.Store.Index.At(p.x, p.z);
            if (home != null) Notify.Chat(builder, L.T("anchor.backup", ("anchor", L.Anchor), ("claim", home.DisplayName)));
        }

        private static bool TryGetBuilder(ulong claimedOwner, out ulong steamId, out string name)
        {
            steamId = 0;
            name = null;
            switch (SenderContext.CurrentOrigin)
            {
                case SenderContext.Origin.Network:
                    if (!SenderContext.TryGetSender(out var sender) || sender.SteamId != claimedOwner) return false;
                    steamId = sender.SteamId;
                    name = World.NameOf(steamId);
                    return true;
                case SenderContext.Origin.Local:
                    var host = GameManager.IsBatchMode ? null : Human.LocalHuman;
                    if (host == null) return false;
                    steamId = Identity.SteamIdOf(host);
                    name = Identity.NameOf(host);
                    return Identity.IsValidSteamId(steamId) && steamId == claimedOwner;
                default:
                    return false;
            }
        }

        private static void DestroyPrefix(Thing __0)
        {
            try
            {
                if (!InWorld || !(__0 is Structure)) return;
                ulong remover = Remover();
                if (IsAnchor(__0))
                {
                    var claim = Plugin.Store.Index.ByAnchor(__0.ReferenceId);
                    if (claim != null) AnchorGone(claim, __0.ReferenceId, remover);
                }
                ClaimActions.Removed(__0.Position, remover);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Handling a removed structure failed: {ex}");
            }
        }

        private static ulong Remover()
        {
            switch (SenderContext.CurrentOrigin)
            {
                case SenderContext.Origin.Network:
                    return SenderContext.TryGetSender(out var sender) ? sender.SteamId : 0;
                case SenderContext.Origin.Local:
                    var host = GameManager.IsBatchMode ? null : Human.LocalHuman;
                    return host != null ? Identity.SteamIdOf(host) : 0;
                default:
                    return 0;
            }
        }

        private static void AnchorGone(Claim claim, long anchorId, ulong remover)
        {
            if (!claim.IsActive)
            {
                Plugin.Store.Update(claim.Id, c => c.AnchorId = 0);
                return;
            }
            ulong told = claim.IsServerOwned ? remover : claim.OwnerId;
            bool tell = Identity.IsValidSteamId(told);
            var next = ClaimActions.HandOver(claim, anchorId);
            if (next != null)
            {
                Plugin.Log.LogInfo($"{claim.DisplayName}: anchor moved to #{next.ReferenceId}.");
                if (tell)
                    Notify.Chat(told, L.T("anchor.handover", ("claim", claim.DisplayName), ("anchor", L.Anchor),
                        ("x", $"{next.Position.x:0}"), ("z", $"{next.Position.z:0}")));
                return;
            }
            Plugin.Log.LogInfo($"{claim.DisplayName} ended: its {AnchorName} was removed or destroyed.");
            if (tell) Notify.Popup(told, Texts.Ended(claim));
        }

        public static void ValidateAfterLoad()
        {
            if (_validated || !GameManager.RunSimulation) return;
            _validated = true;
            try
            {
                foreach (var claim in new List<Claim>(Plugin.Store.Index.Claims))
                {
                    if (claim.AnchorId == 0) continue;
                    var anchor = Thing.Find(claim.AnchorId);
                    bool exists = anchor != null && !anchor.BeingDestroyed;
                    if (exists && IsAnchor(anchor)) continue;
                    Plugin.Log.LogWarning(exists
                        ? $"{claim.DisplayName}: its anchor (#{claim.AnchorId}) is no {AnchorName}."
                        : $"{claim.DisplayName}: its {AnchorName} (#{claim.AnchorId}) no longer exists.");
                    AnchorGone(claim, claim.AnchorId, 0);
                }
                FirstStart.Run();
                ClaimActions.RegrowAll();
                Markers.Update();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Checking the claims after loading failed: {ex}");
            }
        }

        public static void OnWorldLeft()
        {
            _validated = false;
            WaitingForPin.Clear();
        }
    }

    public static class Notify
    {
        public static bool IsHost(ulong steamId) =>
            !GameManager.IsBatchMode && Human.LocalHuman != null && Identity.SteamIdOf(Human.LocalHuman) == steamId;

        public static Client ClientOf(ulong steamId)
        {
            foreach (var client in NetworkBase.Clients)
                if (client != null && !client.IsHost && client.ClientId == steamId) return client;
            return null;
        }

        private static readonly List<(ulong SteamId, string Text)> Waiting = new List<(ulong, string)>();

        public static void Popup(ulong steamId, string text)
        {
            if (World.IsJoinPause)
            {
                Waiting.Add((steamId, text));
                return;
            }
            text = Texts.Style(text);
            try
            {
                if (IsHost(steamId)) { AnnounceMessage.Display(text); return; }
                var client = ClientOf(steamId);
                if (client == null) return;
                var parts = WindowParts.Split(text);
                for (int i = parts.Count - 1; i >= 0; i--)
                    NetworkServer.SendToClient(new AnnounceMessage { AnnounceText = parts[i] }, NetworkChannel.GeneralTraffic, client);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Could not show a message to {steamId}: {ex.Message}");
            }
        }

        public static void Tick()
        {
            if (Waiting.Count == 0 || World.IsJoinPause) return;
            var due = Waiting.ToArray();
            Waiting.Clear();
            foreach (var (steamId, text) in due) Popup(steamId, text);
        }

        public static void Reset() => Waiting.Clear();

        public static void Chat(ulong steamId, string text)
        {
            if (IsHost(steamId)) { Identity.PrintLocal(text); return; }
            RemoteChat.SendPrivate(ClientOf(steamId), text);
        }

        public static bool IsHere(ulong steamId) => IsHost(steamId) || ClientOf(steamId) != null;

        public static void Tell(ulong steamId, string text)
        {
            if (!Identity.IsValidSteamId(steamId) || string.IsNullOrEmpty(text)) return;
            if (IsHere(steamId)) Chat(steamId, text);
            else Plugin.Players.GetOrAdd(steamId).Notices.Add(text);
        }

        public static void PopupOrLater(ulong steamId, string text)
        {
            if (IsHere(steamId)) Popup(steamId, text);
            else Plugin.Players.GetOrAdd(steamId).Notices.Add(text);
        }
    }
}
