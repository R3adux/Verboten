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
        private const float ReadAtLeast = 2f, ReadAtMost = 30f, StepWhileMoving = 0.25f, ParkedAfter = 2f;
        private const float JustKicked = 600f, Leaving = 5f;
        private const float FeetReach = 0.7f, FeetWidth = 0.95f;

        private sealed class Inside
        {
            public string ClaimId;
            public float Wait;
            public float Deadline;
            public float LeftAt;
            public int NextLine;

            public void Start(float now)
            {
                Deadline = now + Wait;
                NextLine = Countdown.FirstLine(Mathf.RoundToInt(Wait));
            }
        }

        private const float CountdownMemory = 10f;

        private static readonly Dictionary<ulong, Inside> Countdowns = new Dictionary<ulong, Inside>();
        private static readonly Dictionary<ulong, float> Reading = new Dictionary<ulong, float>();
        private static readonly Dictionary<ulong, (string ClaimId, float At)> LastKick = new Dictionary<ulong, (string, float)>();
        private static readonly Dictionary<ulong, Vector3> LastPosition = new Dictionary<ulong, Vector3>();
        private static readonly Dictionary<ulong, float> LastMove = new Dictionary<ulong, float>();
        private static readonly Dictionary<(ulong, string), float> LastApproach = new Dictionary<(ulong, string), float>();
        private static HashSet<(ulong, string)> _inZone = new HashSet<(ulong, string)>();
        private static readonly Dictionary<ulong, List<float>> Kicks = new Dictionary<ulong, List<float>>();
        private static readonly Dictionary<ulong, float> BlockedUntil = new Dictionary<ulong, float>();
        private static readonly Collider[] Touching = new Collider[64];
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
                foreach (var c in Countdowns.Values) c.Start(now);
                foreach (var id in new List<ulong>(Reading.Keys)) Reading[id] = now;
                return;
            }
            if (now < _next) return;
            _next = now + Interval;

            var index = Plugin.Store.Index;
            var stillInside = new HashSet<ulong>();
            var inZone = new HashSet<(ulong, string)>();
            foreach (var human in Human.AllHumans)
            {
                if (human == null || human.State != EntityState.Alive) continue;
                if (!GameManager.IsBatchMode && human == Human.LocalHuman) continue;
                ulong id = Identity.SteamIdOf(human);
                if (!Identity.IsValidSteamId(id) || !Online.Contains(id)) continue;
                if (Identity.IsProvenAdmin(id)) continue;
                if (Pins.IsLocked(id)) continue;
                if (LastKick.TryGetValue(id, out var kick) && now - kick.At < Leaving) continue;

                var p = human.Position;
                bool hadBefore = LastPosition.TryGetValue(id, out var before);
                LastPosition[id] = p;
                bool moving = hadBefore && new Vector2(p.x - before.x, p.z - before.z).magnitude > StepWhileMoving;
                if (moving) LastMove[id] = now;

                var claim = index.At(p.x, p.z);
                if (claim != null && (claim.PermissionsOf(id) & Permission.Entry) == 0)
                {
                    if (Commands.IsInvited(id, claim))
                    {
                        Countdowns.Remove(id);
                        continue;
                    }
                    stillInside.Add(id);
                    HandleInside(human, id, claim, hadBefore && claim.Contains(before.x, before.z), moving, now);
                    continue;
                }
                if (claim != null) continue;
                var near = index.FirstBlockingNear(p.x, p.z, ClaimGeometry.Zone, id, Permission.Entry, c => Commands.IsInvited(id, c));
                if (near == null) continue;
                Approach(human, id, near, now);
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

        private static void Approach(Human human, ulong id, Claim claim, float now)
        {
            if (!Upkeep.IsGreeted(id)) return;
            var key = (id, claim.Id);
            if (ShowBorder(human, id, claim, true, now)) { LastApproach[key] = now; return; }
            if (LastApproach.TryGetValue(key, out float last) && now - last < ApproachRepeat) return;
            LastApproach[key] = now;
            Notify.Chat(id, L.T("trespass.approach", ("claim", claim.DisplayName), ("seconds", KickAfter)));
        }

        private static bool ShowBorder(Human human, ulong id, Claim claim, bool outside, float now)
        {
            if (!Upkeep.IsGreeted(id)) return false;
            var player = Plugin.Players.GetOrAdd(id);
            if (player.BorderShown || !MayStop(human, id, now)) return false;
            player.BorderShown = true;
            bool justKicked = outside && LastKick.TryGetValue(id, out var kick) && kick.ClaimId == claim.Id && now - kick.At < JustKicked;
            LastKick.Remove(id);
            Reading[id] = now;
            Notify.Popup(id, Texts.Border(claim, justKicked));
            if (!BorderDisplay.IsShowing(id)) BorderDisplay.ShowClaim(id, claim, BorderDisplay.Duration);
            return true;
        }

        private static bool MayStop(Human human, ulong id, float now)
        {
            if (human.ParentSlot?.Parent != null) return !LastMove.TryGetValue(id, out float moved) || now - moved >= ParkedAfter;
            return IsOnGround(human);
        }

        private static bool IsOnGround(Human human)
        {
            var body = human.MasterCollider;
            if (body == null) return false;
            var feet = body.transform.position + Vector3.up * body.radius;
            int count = Physics.OverlapCapsuleNonAlloc(feet, feet + Vector3.down * FeetReach, body.radius * FeetWidth, Touching, human.AllButPlayerImmune, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (Touching[i].GetComponentInParent<Human>() != human) return true;
            return false;
        }

        private static bool IsReading(ulong id, bool moving, float now)
        {
            if (!Reading.TryGetValue(id, out float since)) return false;
            float open = now - since;
            if (open < ReadAtLeast || (open < ReadAtMost && !moving)) return true;
            Reading.Remove(id);
            return false;
        }

        private static void HandleInside(Human human, ulong id, Claim claim, bool claimCameToThem, bool moving, float now)
        {
            if (ShowBorder(human, id, claim, false, now)) Countdowns.Remove(id);
            if (IsReading(id, moving, now)) return;
            if (!Countdowns.TryGetValue(id, out var c) || c.ClaimId != claim.Id)
            {
                Countdowns[id] = c = new Inside { ClaimId = claim.Id, Wait = claimCameToThem ? Mathf.Max(Grace, KickAfter) : KickAfter };
                c.Start(now);
                Notify.Chat(id, L.T("trespass.inside", ("claim", claim.DisplayName), ("seconds", $"{c.Wait:0}")));
                Incidents.Add(claim, L.T("incident.entered", ("player", Identity.NameOf(human))));
                return;
            }
            if (now < c.Deadline)
            {
                int left = Mathf.CeilToInt(c.Deadline - now);
                if (!Countdown.IsDue(left, ref c.NextLine)) return;
                Notify.Chat(id, L.T("trespass.countdown", ("claim", claim.DisplayName), ("seconds", left)));
                return;
            }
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
            Plugin.Players.GetOrAdd(id).BorderShown = false;
            LastKick[id] = (claim.Id, now);
            Reading.Remove(id);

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

        public static void Reset()
        {
            Countdowns.Clear();
            Reading.Clear();
            LastKick.Clear();
            LastPosition.Clear();
            LastMove.Clear();
            LastApproach.Clear();
            _inZone.Clear();
        }
    }
}
