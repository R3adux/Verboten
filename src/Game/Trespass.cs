using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Trespass
    {
        private const float Interval = 0.5f;
        public static int KickAfter => Mathf.Clamp(Plugin.Settings.KickAfterSeconds.Value, 2, 60);
        private const float Grace = 10f;
        private const float ApproachRepeat = 3600f;
        private const int KicksBeforeBlock = 3;
        private const float KickWindow = 1800f;
        private const float BlockFor = 1800f;
        private const float OfflineCheckEvery = 5f;
        private const int MaxMoves = 3;

        private sealed class Inside
        {
            public string ClaimId;
            public float Wait;
            public float Deadline;
            public float LeftAt;
        }

        private const float CountdownMemory = 10f;

        private static readonly Dictionary<ulong, Inside> Countdowns = new Dictionary<ulong, Inside>();
        private static readonly Dictionary<ulong, Vector3> LastPosition = new Dictionary<ulong, Vector3>();
        private static readonly Dictionary<(ulong, string), float> LastApproach = new Dictionary<(ulong, string), float>();
        private static HashSet<(ulong, string)> _inZone = new HashSet<(ulong, string)>();
        private static readonly Dictionary<ulong, List<float>> Kicks = new Dictionary<ulong, List<float>>();
        private static readonly Dictionary<ulong, float> BlockedUntil = new Dictionary<ulong, float>();
        private static float _next, _nextOffline;
        private static Dictionary<long, int> _moves = new Dictionary<long, int>();

        public static bool IsBlocked(ulong steamId, out int minutesLeft)
        {
            minutesLeft = 0;
            if (!BlockedUntil.TryGetValue(steamId, out float until)) return false;
            float left = until - Time.unscaledTime;
            if (left <= 0f) { BlockedUntil.Remove(steamId); return false; }
            minutesLeft = Mathf.CeilToInt(left / 60f);
            return true;
        }

        public static void Tick()
        {
            if (!GameManager.RunSimulation || GameManager.GameState != GameState.Running) return;
            float now = Time.unscaledTime;
            if (World.IsJoinPause)
            {
                foreach (var c in Countdowns.Values) c.Deadline = now + c.Wait;
                return;
            }
            if (now < _next) return;
            _next = now + Interval;

            var index = Plugin.Store.Index;
            if (index.Count == 0)
            {
                Countdowns.Clear();
                LastPosition.Clear();
                _inZone.Clear();
                _moves.Clear();
                return;
            }

            var stillInside = new HashSet<ulong>();
            var inZone = new HashSet<(ulong, string)>();
            foreach (var human in Human.AllHumans)
            {
                if (human == null || human.State != EntityState.Alive) continue;
                if (!GameManager.IsBatchMode && human == Human.LocalHuman) continue;
                ulong id = Identity.SteamIdOf(human);
                if (!Identity.IsValidSteamId(id) || !Online.Contains(id)) continue;
                if (IsVerifiedAdmin(id)) continue;
                if (Pins.IsLocked(id)) continue;

                var p = human.Position;
                LastPosition.TryGetValue(id, out var before);
                bool hadBefore = LastPosition.ContainsKey(id);
                LastPosition[id] = p;

                var claim = index.At(p.x, p.z);
                if (claim != null && (claim.PermissionsOf(id) & Permission.Entry) == 0)
                {
                    stillInside.Add(id);
                    HandleInside(human, id, claim, hadBefore && claim.Contains(before.x, before.z), now);
                    continue;
                }
                if (claim != null) continue;
                var near = index.FirstBlockingNear(p.x, p.z, ClaimGeometry.Zone, id, Permission.Entry);
                if (near == null) continue;
                Approach(id, near, now);
                if (inZone.Add((id, near.Id)) && !_inZone.Contains((id, near.Id)) && !BorderDisplay.IsShowing(id))
                    BorderDisplay.ShowClaim(id, near, BorderDisplay.Duration);
            }
            _inZone = inZone;

            foreach (var kv in new List<KeyValuePair<ulong, Inside>>(Countdowns))
            {
                if (stillInside.Contains(kv.Key)) { kv.Value.LeftAt = 0f; continue; }
                if (kv.Value.LeftAt <= 0f) kv.Value.LeftAt = now;
                else if (now - kv.Value.LeftAt > CountdownMemory) Countdowns.Remove(kv.Key);
            }

            if (now >= _nextOffline)
            {
                _nextOffline = now + OfflineCheckEvery;
                MoveOfflineStrangersOut(index);
            }
        }

        private static void Approach(ulong id, Claim claim, float now)
        {
            var key = (id, claim.Id);
            if (LastApproach.TryGetValue(key, out float last) && now - last < ApproachRepeat) return;
            LastApproach[key] = now;
            Notify.Chat(id, L.T("trespass.approach", ("claim", claim.DisplayName), ("seconds", KickAfter)));
        }

        private static void HandleInside(Human human, ulong id, Claim claim, bool claimCameToThem, float now)
        {
            if (!Countdowns.TryGetValue(id, out var c) || c.ClaimId != claim.Id)
            {
                float wait = claimCameToThem ? Mathf.Max(Grace, KickAfter) : KickAfter;
                Countdowns[id] = new Inside { ClaimId = claim.Id, Wait = wait, Deadline = now + wait };
                Notify.Chat(id, L.T("trespass.inside", ("claim", claim.DisplayName), ("seconds", $"{wait:0}")));
                Incidents.Add(claim, L.T("incident.entered", ("player", Identity.NameOf(human))));
                return;
            }
            if (now < c.Deadline) return;
            Countdowns.Remove(id);
            Kick(id, Identity.NameOf(human), claim, now);
        }

        private static void Kick(ulong id, string name, Claim claim, float now)
        {
            var client = Notify.ClientOf(id);
            if (client == null) return;

            if (!Kicks.TryGetValue(id, out var times)) Kicks[id] = times = new List<float>();
            times.RemoveAll(t => now - t > KickWindow);
            times.Add(now);
            bool block = times.Count >= KicksBeforeBlock;
            if (block)
            {
                BlockedUntil[id] = now + BlockFor;
                times.Clear();
            }

            string message = block
                ? L.T("trespass.blocked", ("claim", claim.DisplayName), ("minutes", $"{BlockFor / 60f:0}"))
                : L.T("trespass.kicked", ("claim", claim.DisplayName));
            Plugin.Log.LogInfo($"Disconnected {name} ({id}): stayed in {claim.DisplayName}." + (block ? " Blocked for 30 min." : ""));
            SenderContext.RemoveFromServer(client, message);
        }

        private static void MoveOfflineStrangersOut(ClaimIndex index)
        {
            var movesNow = new Dictionary<long, int>();
            foreach (var human in Human.AllHumans)
            {
                if (human == null) continue;
                bool body = human.State == EntityState.Dead || human.State == EntityState.Decay;
                ulong id = Identity.SteamIdOf(human);
                if (!Identity.IsValidSteamId(id) || (!body && Online.Contains(id))) continue;
                var p = human.Position;
                var claim = index.At(p.x, p.z);
                var needs = body ? Permission.Containers : Permission.Entry;
                if (claim == null || (claim.PermissionsOf(id) & needs) == needs) continue;

                string what = body ? "body" : "character";
                _moves.TryGetValue(human.ReferenceId, out int moves);
                if (moves > MaxMoves) { movesNow[human.ReferenceId] = moves; continue; }
                if (moves == MaxMoves)
                {
                    movesNow[human.ReferenceId] = MaxMoves + 1;
                    Plugin.Log.LogWarning($"The {what} of {human.DisplayName} ({id}) keeps ending up in {claim.DisplayName} – left there.");
                    continue;
                }
                var seat = human.ParentSlot?.Parent;
                if (seat != null && !human.ExitAnything())
                {
                    movesNow[human.ReferenceId] = MaxMoves + 1;
                    Plugin.Log.LogWarning($"The {what} of {human.DisplayName} ({id}) sits in {seat.DisplayName} in {claim.DisplayName}, " +
                                          "which the game does not let it leave now – left there.");
                    continue;
                }
                World.Teleport(human, World.ExitPoint(claim, p));
                movesNow[human.ReferenceId] = moves + 1;
                string from = seat != null ? $", out of {seat.DisplayName}" : "";
                Plugin.Log.LogInfo(body
                    ? $"Moved the body of {human.DisplayName} ({id}) out of {claim.DisplayName}{from}: its things are theirs."
                    : $"Moved the character of {human.DisplayName} ({id}) out of {claim.DisplayName}{from} (player offline).");
            }
            _moves = movesNow;
        }

        private static bool IsVerifiedAdmin(ulong id)
        {
            var client = Notify.ClientOf(id);
            return client != null && SenderContext.IsVerifiedConnection(client.connectionId, id) && Identity.IsAdminId(id);
        }

        public static void Reset()
        {
            Countdowns.Clear();
            LastPosition.Clear();
            LastApproach.Clear();
            _inZone.Clear();
        }
    }
}
