using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Upkeep
    {
        private const float PlayerCheckEvery = 1f;

        private static float _nextMinute, _nextPlayers;
        private static readonly HashSet<ulong> OnlineBefore = new HashSet<ulong>();
        private static readonly HashSet<ulong> Greeted = new HashSet<ulong>();
        private static readonly HashSet<(ulong, string)> AbandonedHinted = new HashSet<(ulong, string)>();

        public static void Tick()
        {
            if (!GameManager.RunSimulation || GameManager.GameState != GameState.Running) return;
            float now = Time.unscaledTime;
            if (_nextMinute <= 0f) _nextMinute = now + 60f;
            if (now >= _nextMinute)
            {
                _nextMinute = now + 60f;
                World.Minute++;
                try { OnMinute(); }
                catch (Exception ex) { Plugin.Log.LogError($"Minute upkeep failed: {ex}"); }
            }
            if (now >= _nextPlayers)
            {
                _nextPlayers = now + PlayerCheckEvery;
                try { Identity.RefreshServerAdmins(); }
                catch (Exception ex) { Plugin.Log.LogError($"Working out the admins of the server's claims failed: {ex}"); }
                try { WatchPlayers(); }
                catch (Exception ex) { Plugin.Log.LogError($"Player upkeep failed: {ex}"); }
                try { Hazards.Watch(); }
                catch (Exception ex) { Plugin.Log.LogError($"Watching for fire and gas failed: {ex}"); }
                try { ClaimActions.ShrinkDue(); }
                catch (Exception ex) { Plugin.Log.LogError($"Shrinking claims failed: {ex}"); }
            }
        }

        public static bool IsGreeted(ulong id) => Greeted.Contains(id);

        public static void Reset()
        {
            _nextMinute = 0f;
            Identity.ResetServerAdmins();
            Hazards.Reset();
            OnlineBefore.Clear();
            Greeted.Clear();
            AbandonedHinted.Clear();
        }

        private static void OnMinute()
        {
            foreach (var (id, name) in OnlinePlayers())
                if (Greeted.Contains(id)) Plugin.Players.Seen(id, name, World.Minute);

            int expiry = Math.Max(1, Plugin.Settings.ClaimExpiryDays.Value) * 1440;
            var comeBack = new List<Claim>();
            Plugin.Store.Batch(list =>
            {
                bool changed = false;
                foreach (var c in list)
                {
                    if (c.IsServerOwned) continue;
                    if (!c.IsActive)
                    {
                        if (Online.Contains(c.OwnerId)) comeBack.Add(c);
                        continue;
                    }
                    changed = true;
                    if (c.HasGuardianOnline(Online.Contains))
                        c.AbsentMinutes = 0;
                    else if (++c.AbsentMinutes >= expiry)
                    {
                        c.State = ClaimState.Abandoned;
                        Plugin.Log.LogInfo($"{c.DisplayName} abandoned: owner, friends and co-builders away for {Plugin.Settings.ClaimExpiryDays.Value} days.");
                    }
                }
                return changed;
            });
            foreach (var c in comeBack) WelcomeBack(c, joined: false);
            Agreement.Review();
            Markers.Update();
        }

        private static void WelcomeBack(Claim c, bool joined)
        {
            if (!ClaimActions.Reactivate(c))
            {
                if (joined) Notify.Chat(c.OwnerId, L.T("welcome_back_limit", ("claim", c.DisplayName), ("max", ClaimActions.MaxClaims)));
                return;
            }
            var now = Plugin.Store.Index.FindById(c.Id);
            Notify.Chat(c.OwnerId, now != null && now.IsActive
                ? L.T("welcome_back", ("claim", now.DisplayName))
                : L.T("welcome_back_failed", ("claim", c.DisplayName)));
        }

        public static IEnumerable<(ulong Id, string Name)> OnlinePlayers()
        {
            if (!GameManager.IsBatchMode && Human.LocalHuman != null)
                yield return (Identity.SteamIdOf(Human.LocalHuman), Human.LocalHuman.DisplayName);
            foreach (var client in NetworkBase.Clients)
                if (client != null && !client.IsHost && Identity.IsValidSteamId(client.ClientId))
                    yield return (client.ClientId, client.name);
        }

        private static void WatchPlayers()
        {
            var now = new HashSet<ulong>();
            foreach (var (id, name) in OnlinePlayers())
            {
                if (!Identity.IsValidSteamId(id)) continue;
                now.Add(id);
                var human = SenderContext.CharacterOf(id);
                if (human == null) continue;

                if (!Greeted.Contains(id))
                {
                    if (World.IsJoinPause) continue;
                    Greeted.Add(id);
                    Joined(id, name);
                }
                Hints(id, human);
            }
            foreach (var id in OnlineBefore)
                if (!now.Contains(id)) Greeted.Remove(id);
            OnlineBefore.Clear();
            OnlineBefore.UnionWith(now);
        }

        private static void Joined(ulong id, string name)
        {
            var known = Plugin.Players.Get(id);
            long since = known?.LastSeenMinute ?? World.Minute;

            if (!BelongsToAClaim(id))
            {
                var player = Plugin.Players.GetOrAdd(id);
                if (!player.RulesShown)
                {
                    player.RulesShown = true;
                    Notify.Popup(id, Texts.Welcome(Plugin.Store.Index.Abandoned.Count));
                }
                else foreach (var line in Texts.JoinLines(Plugin.Store.Index.Abandoned.Count)) Notify.Chat(id, line);
            }
            var record = Plugin.Players.GetOrAdd(id);
            foreach (var notice in record.Notices) Notify.Popup(id, notice);
            record.Notices.Clear();
            if (Pins.IsLocked(id)) Notify.Popup(id, L.T("join.pin_locked"));
            Plugin.Players.Seen(id, name, World.Minute);
            foreach (var c in Plugin.Store.Index.Claims)
                if (c.OwnerId == id && c.OwnerName == id.ToString()) Plugin.Store.Update(c.Id, x => x.OwnerName = World.NameOf(id));

            string away = Incidents.SummaryFor(id, since);
            if (away != null) Notify.Chat(id, away);

            foreach (var c in Plugin.Store.Index.Abandoned)
                if (c.OwnerId == id) WelcomeBack(c, joined: true);
            Agreement.Joined(id);
        }

        private static bool BelongsToAClaim(ulong id)
        {
            foreach (var c in Plugin.Store.Index.Claims)
                if (c.IsServerOwned ? c.RoleOf(id) == Role.Owner : c.RoleOf(id) != Role.None) return true;
            return false;
        }

        private static void Hints(ulong id, Human human)
        {
            var p = human.Position;
            var abandoned = Plugin.Store.Index.AbandonedAt(p.x, p.z);
            if (abandoned != null && abandoned.OwnerId != id && AbandonedHinted.Add((id, abandoned.Id)))
            {
                bool hasAnchor = abandoned.AnchorId != 0 && Thing.Find(abandoned.AnchorId) != null;
                Notify.Chat(id, hasAnchor
                    ? L.T("abandoned.enter_take", ("owner", abandoned.OwnerName))
                    : L.T("abandoned.enter_build", ("owner", abandoned.OwnerName), ("anchor", L.Anchor)));
            }
        }

    }
}
