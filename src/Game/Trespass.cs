using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Trespass
    {
        private const float Interval = 0.5f;
        private const float NoticeEvery = 3600f;
        private const float OfflineCheckEvery = 5f;
        private const int MaxMoves = 3;

        private static readonly Dictionary<(ulong, string), float> LastNotice = new Dictionary<(ulong, string), float>();
        private static HashSet<(ulong, string)> _inZone = new HashSet<(ulong, string)>();
        private static Dictionary<long, int> _moves = new Dictionary<long, int>();
        private static readonly Dictionary<long, ulong> LastAboard = new Dictionary<long, ulong>();
        private static float _next, _nextOffline;

        public static bool CameWith(Thing vehicle, ulong id) => LastAboard.TryGetValue(vehicle.ReferenceId, out ulong last) && last == id;

        public static void Tick()
        {
            if (!GameManager.RunSimulation || GameManager.GameState != GameState.Running || World.IsJoinPause) return;
            float now = Time.unscaledTime;
            if (now < _next) return;
            _next = now + Interval;

            var index = Plugin.Store.Index;
            WatchBorders(index, now);
            if (now < _nextOffline) return;
            _nextOffline = now + OfflineCheckEvery;
            MoveOfflineStrangersOut(index);
        }

        private static void WatchBorders(ClaimIndex index, float now)
        {
            var inZone = new HashSet<(ulong, string)>();
            foreach (var human in Human.AllHumans)
            {
                if (human == null || human.State != EntityState.Alive) continue;
                ulong id = Identity.SteamIdOf(human);
                if (human.ParentSlot?.Parent is IPlayerVehicle vehicle) LastAboard[vehicle.ReferenceId] = id;
                if (!GameManager.IsBatchMode && human == Human.LocalHuman) continue;
                if (!Identity.IsValidSteamId(id) || !Online.Contains(id) || !Upkeep.IsGreeted(id) || Identity.IsProvenAdmin(id)) continue;

                var p = human.Position;
                var claim = index.At(p.x, p.z) ?? index.FirstBlockingNear(p.x, p.z, ClaimGeometry.Zone, id, Permission.Entry);
                if (claim == null || (claim.PermissionsOf(id) & Permission.Entry) != 0) continue;

                var key = (id, BorderDisplay.GroupOf(claim)[0].Id);
                if (inZone.Add(key) && !_inZone.Contains(key) && !BorderDisplay.IsShowing(id)) BorderDisplay.ShowClaim(id, claim);
                if (LastNotice.TryGetValue(key, out float last) && now - last < NoticeEvery) continue;
                LastNotice[key] = now;
                Notify.Chat(id, L.T("trespass.approach", ("claim", claim.DisplayName), ("m", $"{ClaimGeometry.Zone:0}")));
            }
            _inZone = inZone;
        }

        private static void MoveOfflineStrangersOut(ClaimIndex index)
        {
            var movesNow = new Dictionary<long, int>();
            foreach (var human in Human.AllHumans)
            {
                if (human == null) continue;
                bool body = Identity.IsBody(human);
                ulong id = Identity.SteamIdOf(human);
                if (!Identity.IsValidSteamId(id) || (!body && Online.Contains(id))) continue;
                var p = human.Position;
                var needs = body ? Permission.Containers : Permission.Entry;
                var dragged = World.Dragged(human);
                var here = index.FirstBlockingNear(p.x, p.z, 0f, id, needs);
                var claim = here;
                foreach (var thing in dragged)
                    claim = claim ?? index.FirstBlockingNear(thing.Position.x, thing.Position.z, 0f, id, needs);
                if (claim == null || human.IsBeingDragged) continue;

                var exit = here != null ? World.ExitPoint(claim, p) : p;
                var spot = exit;
                foreach (var thing in dragged)
                {
                    OnServer.MoveToWorld(thing);
                    if (!(thing is Human)) World.Teleport(thing, spot = World.NextTo(spot, claim, id));
                }
                if (here == null) continue;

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
                World.Teleport(human, exit);
                movesNow[human.ReferenceId] = moves + 1;
                string from = seat != null ? $", out of {seat.DisplayName}" : "";
                Plugin.Log.LogInfo(body
                    ? $"Moved the body of {human.DisplayName} ({id}) out of {claim.DisplayName}{from}: its things are theirs."
                    : $"Moved the character of {human.DisplayName} ({id}) out of {claim.DisplayName}{from} (player offline).");
            }
            _moves = movesNow;
        }

        public static void Reset()
        {
            LastNotice.Clear();
            _inZone.Clear();
            LastAboard.Clear();
        }
    }
}
