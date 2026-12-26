using System;
using System.Collections.Generic;
using System.Globalization;
using Assets.Scripts;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Commands
    {
        public const string Word = "claim";
        private static readonly string[] ChatPrefixes = { "/claim", "!claim" };

        public static bool IsChatCommand(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.TrimStart();
            foreach (var p in ChatPrefixes)
                if (text.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                    && (text.Length == p.Length || char.IsWhiteSpace(text[p.Length])))
                    return true;
            return false;
        }

        public static string[] ArgsFromChat(string text)
        {
            var parts = text.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var args = new string[Math.Max(0, parts.Length - 1)];
            Array.Copy(parts, 1, args, 0, args.Length);
            return args;
        }

        public static void Execute(Actor actor, string[] args)
        {
            try
            {
                if (!GameManager.RunSimulation)
                {
                    actor.Reply(L.T("cmd.server_only"));
                    return;
                }
                string verb = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
                string rest = args.Length > 1 ? string.Join(" ", args, 1, args.Length - 1) : string.Empty;
                bool admin = Identity.IsAdmin(actor);
                if (verb != "pin" && !verb.StartsWith("help") && Pins.IsLocked(actor.SteamId))
                {
                    actor.Reply(L.T("cmd.locked"));
                    return;
                }
                if (verb.StartsWith("help"))
                {
                    Help(actor, admin, int.TryParse(verb.Length > 4 ? verb.Substring(4) : rest, out int page) ? page : 1);
                    return;
                }
                switch (verb)
                {
                    case "pin": Pins.Command(actor, rest, admin, text => ResolvePlayer(actor, null, null, text, out ulong id, out _) ? id : 0); break;
                    case "info": Info(actor, rest, admin); break;
                    case "check": Check(actor); break;
                    case "show": ShowBorders(actor); break;
                    case "find": Find(actor); break;
                    case "take": Take(actor); break;
                    case AddVerb: Add(actor, args); break;
                    case "yes": Yes(actor); break;
                    case RemoveVerb: Remove(actor, rest); break;
                    case "name": Rename(actor, rest); break;
                    case OwnerVerb: Transfer(actor, rest, admin); break;
                    case "delete": Delete(actor, rest, admin); break;
                    case "list" when admin: List(actor); break;
                    case "status" when admin: foreach (var line in Hooks.Report()) actor.Reply(line); break;
                    default: Help(actor, admin); break;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Error in claim command: {ex}");
                actor.Reply(L.T("cmd.error"));
            }
        }

        private static int ExpiryDays => Math.Max(1, Plugin.Settings.ClaimExpiryDays.Value);

        private static void Help(Actor a, bool admin, int page = 1)
        {
            if (a.HasPosition && Identity.IsValidSteamId(a.SteamId))
            {
                var mine = Here(a) ?? NearestOwned(a);
                if (mine != null && mine.RoleOf(a.SteamId) == Role.None && !admin) mine = NearestOwned(a);
                var role = mine?.RoleOf(a.SteamId) ?? Role.None;
                var map = page <= 1 ? World.SiteMapAround(a.SteamId, a.Position) : null;
                if (map != null && !Notify.IsHost(a.SteamId))
                    map = SiteMap.Fit(map, m => Texts.Style(Texts.Help(a.SteamId, mine, role, admin, page, m)), WindowParts.MaxBytes);
                Notify.Popup(a.SteamId, Texts.Help(a.SteamId, mine, role, admin, page, map));
                return;
            }
            foreach (var line in Texts.Plain(Texts.Help(0, null, Role.None, admin, page)).Split('\n'))
                if (line.Trim().Length > 0) a.Reply(line);
        }

        private static void Info(Actor a, string target, bool admin)
        {
            Claim claim;
            if (target.Length > 0)
            {
                if (!admin) { a.Reply(L.T("info.need_inside")); return; }
                claim = FindForAdmin(a, target);
                if (claim == null) return;
            }
            else
            {
                claim = Here(a) ?? AbandonedHere(a) ?? OnlyOwned(a);
                if (claim == null) { a.Reply(L.T("info.not_inside")); return; }
            }
            foreach (var line in Describe(claim)) a.Reply(line);
            if (!a.IsConsole) a.Reply(L.T("info.you", ("role", L.RoleOn(claim, claim.RoleOf(a.SteamId)))));
            if (claim.IsActive) a.Reply(claim.IsServerOwned ? L.T("info.server") : L.T("info.expiry", ("days", ExpiryDays)));
        }

        private static void Check(Actor a)
        {
            if (!a.HasPosition) { a.Reply(L.T("need_character")); return; }
            var result = ClaimActions.Evaluate(a.SteamId, a.Name, a.Position, 0);
            if (result.Success && result.Claim != null && !result.Claim.IsActive)
            {
                a.Reply(result.Claim.AnchorId != 0
                    ? L.T("check.abandoned_take", ("message", result.Message))
                    : L.T("check.abandoned_build", ("message", result.Message), ("anchor", L.Anchor)));
                return;
            }
            if (!result.Success) { a.Reply(L.T("check.no", ("reason", result.Message + (result.Hint != null ? " " + result.Hint : "")))); return; }
            a.Reply(L.T("check.ok_size", ("anchor", L.Anchor), ("w", $"{result.Claim.Width:0}"), ("d", $"{result.Claim.Depth:0}")));
            if (result.Note != null) a.Reply(result.Note);
        }

        private static void ShowBorders(Actor a)
        {
            if (!a.HasPosition) { a.Reply(L.T("need_character_borders")); return; }
            int shown = BorderDisplay.Start(a);
            a.Reply(shown == 0
                ? L.T("show.none", ("range", $"{BorderDisplay.Range:0}"))
                : L.T("show.some", ("count", shown)));
        }

        private static void Find(Actor a)
        {
            if (!a.HasPosition) { a.Reply(L.T("need_character")); return; }
            var p = a.Position;
            Claim best = null;
            float bestDistance = float.MaxValue;
            foreach (var c in Plugin.Store.Index.Abandoned)
            {
                float d = c.DistanceTo(p.x, p.z);
                if (d < bestDistance) { best = c; bestDistance = d; }
            }
            if (best == null) { a.Reply(L.T("find.none")); return; }
            if (bestDistance <= 0f) { a.Reply(L.T("find.inside", ("owner", best.OwnerName))); return; }
            float cx = (best.MinX + best.MaxX) / 2f, cz = (best.MinZ + best.MaxZ) / 2f;
            a.Reply(L.T("find.nearest", ("claim", best.DisplayName), ("m", $"{bestDistance:0}"), ("dir", L.Direction(cx - p.x, cz - p.z))));
        }

        private static void Take(Actor a)
        {
            var abandoned = AbandonedHere(a);
            if (abandoned == null) { a.Reply(L.T("take.not_inside")); return; }
            if (abandoned.AnchorId == 0 || Assets.Scripts.Objects.Thing.Find(abandoned.AnchorId) == null)
            {
                a.Reply(L.T("take.no_anchor", ("anchor", L.Anchor)));
                return;
            }
            var result = ClaimActions.TakeOver(abandoned, a.SteamId, a.Name, 0, Vector3.zero);
            if (!result.Success) { a.Reply(result.Message); return; }
            Notify.Popup(a.SteamId, Texts.TakenOver(result.Claim));
            BorderDisplay.ShowNewClaim(a.SteamId, result.Claim);
            a.Reply(result.Message);
        }

        private static void Add(Actor a, string[] args)
        {
            if (!Identity.IsValidSteamId(a.SteamId)) { a.Reply(L.T("need_character")); return; }
            var role = Role.Friend;
            int end = args.Length;
            if (args.Length >= 2 && Roles.TryParse(args[args.Length - 1], out var parsed)) { role = parsed; end--; }
            if (end < 2) { ShowPlayers(a, AddVerb); return; }
            string playerText = string.Join(" ", args, 1, end - 1);
            if (role == Role.Guest) AddGuest(a, playerText);
            else OfferFriendship(a, playerText);
        }

        private static void OfferFriendship(Actor a, string playerText)
        {
            if (!ResolvePlayer(a, AddVerb, null, playerText, out ulong id, out string name)) return;
            if (id == a.SteamId) { a.Reply(L.T("add.self")); return; }
            if (Plugin.Store.Friends.Are(a.SteamId, id)) { a.Reply(L.T("add.already", ("player", name))); return; }
            var invite = new Invitations.Invite { Player = id, Name = name, From = a.SteamId, Role = Role.Friend };
            if (!Send(a, invite)) return;
            Notify.Popup(id, Texts.Invitation(a.Name, InviteMinutes));
            a.Reply(L.T("invite.sent", ("player", name), ("min", InviteMinutes)));
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) offered {name} ({id}) a friendship.");
        }

        private static void AddGuest(Actor a, string playerText)
        {
            var claim = Here(a) ?? OnlyOwned(a);
            if (claim == null) { a.Reply(L.T("manage.need_inside")); return; }
            if (claim.IsServerOwned) { a.Reply(L.T("add.server_guest", ("claim", claim.DisplayName))); return; }
            if (claim.OwnerId != a.SteamId) { a.Reply(L.T("manage.only_owner", ("owner", claim.OwnerName))); return; }
            if (!ResolvePlayer(a, AddVerb, claim, playerText, out ulong id, out string name)) return;
            if (id == a.SteamId) { a.Reply(L.T("add.is_owner", ("player", name))); return; }
            bool wasFriend = Plugin.Store.Friends.Are(a.SteamId, id);
            string done = L.T("add.done", ("player", name), ("role", L.Role(Role.Guest)), ("claim", claim.DisplayName));
            if (!wasFriend && claim.FindMember(id) != null) { a.Reply(done); return; }
            if (wasFriend) Part(a.SteamId, a.Name, id, name);
            Plugin.Store.Update(claim.Id, c => c.Members.Add(new ClaimMember { SteamId = id, Name = name, Role = Role.Guest }));
            string notify = L.T("add.notify", ("by", a.Name), ("role", L.Role(Role.Guest)), ("claim", claim.DisplayName));
            if (!wasFriend)
            {
                a.Reply(done);
                Notify.Tell(id, notify);
                return;
            }
            string ended = " " + L.T("parted.friendship") + " ";
            a.Reply(done + ended + L.T("release.edge", ("player", name)));
            Notify.Tell(id, notify + ended + L.T("release.edge", ("player", a.Name)));
        }

        private static readonly Invitations Invites = new Invitations();
        private static int InviteMinutes => Mathf.RoundToInt(Invitations.ValidFor / 60f);

        public static bool IsInvited(ulong player, Claim claim) => Invites.LetsIn(player, claim, Time.unscaledTime);

        private static bool Send(Actor a, Invitations.Invite invite)
        {
            if (!Notify.IsHere(invite.Player)) { a.Reply(L.T("add.offline", ("player", invite.Name))); return false; }
            float now = Time.unscaledTime;
            if (Invites.Add(invite, now)) return true;
            var open = Invites.Open(invite.Player, now);
            int left = open != null ? Mathf.Max(1, Mathf.CeilToInt((open.Until - now) / 60f)) : 1;
            a.Reply(L.T("add.pending", ("player", invite.Name), ("min", left)));
            return false;
        }

        private static void Yes(Actor a)
        {
            var invite = Invites.Accept(a.SteamId, Time.unscaledTime);
            if (invite == null) { a.Reply(L.T("yes.none", ("min", InviteMinutes))); return; }
            if (invite.Role == Role.Owner) { AcceptHandover(a, invite); return; }

            ulong from = invite.From;
            string fromName = World.NameOf(from);
            if (Plugin.Store.Friends.Are(a.SteamId, from)) { a.Reply(L.T("add.already", ("player", fromName))); return; }
            Plugin.Store.Batch(list => RemoveEntries(list, a.SteamId, from));
            Plugin.Store.SetFriends(a.SteamId, from, true);
            Invites.Drop(a.SteamId, from);
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) accepted: friends with {fromName} ({from}) now.");
            a.Reply(L.T("friends.done", ("player", fromName)));
            Notify.Tell(from, L.T("friends.done", ("player", a.Name)));
            foreach (var c in ClaimActions.RefitBetween(a.SteamId, from))
                Notify.Tell(c.OwnerId, L.T("add.refit", ("claim", c.DisplayName), ("player", c.OwnerId == from ? a.Name : fromName),
                    ("w", $"{c.Width:0}"), ("d", $"{c.Depth:0}")));
        }

        private static void AcceptHandover(Actor a, Invitations.Invite invite)
        {
            var claim = Plugin.Store.Index.FindById(invite.ClaimId);
            if (claim == null || !claim.IsActive || claim.OwnerId == a.SteamId || claim.OwnerId != invite.OwnerThen)
            {
                a.Reply(L.T("yes.none", ("min", InviteMinutes)));
                return;
            }
            if (!ClaimActions.CanFound(a.SteamId)) { a.Reply(L.T("owner.limit", ("player", a.Name), ("max", ClaimActions.MaxClaims))); return; }
            ulong oldOwner = claim.OwnerId;
            string oldName = claim.OwnerName, claimName = claim.DisplayName, name = invite.Name;
            Plugin.Store.Update(claim.Id, c =>
            {
                c.Members.RemoveAll(m => m.SteamId == a.SteamId);
                c.OwnerId = a.SteamId;
                c.OwnerName = name;
            });
            int moved = ClaimActions.NewOwner(claim.Id, claimName, oldOwner, a.SteamId, name);
            Plugin.Log.LogInfo($"{name} ({a.SteamId}) accepted: owner of {claimName} now (was {oldName}, {oldOwner}).");
            bool community = oldOwner == Claim.ServerOwner;
            a.Reply(community ? L.T("owner.notify_server", ("claim", claimName)) : L.T("owner.notify", ("old", oldName), ("claim", claimName)));
            string done = community
                ? L.T("owner.done_server", ("claim", claimName), ("player", name))
                : L.T("owner.done", ("claim", claimName), ("player", name), ("old", oldName));
            if (invite.From != a.SteamId) Notify.Tell(invite.From, done);
            if (oldOwner != invite.From) Notify.Tell(oldOwner, done);
        }

        public static void Reset()
        {
            Invites.Clear();
            Lists.Clear();
        }

        private const string AddVerb = "add", RemoveVerb = "remove", OwnerVerb = "owner";
        private const int PlayersPerLine = 5;
        private static readonly NumberedLists Lists = new NumberedLists();

        private static void ShowPlayers(Actor a, string verb)
        {
            var players = verb == RemoveVerb ? RelatedPlayers(a.SteamId) : OthersOnline(a.SteamId);
            var ids = new List<ulong>();
            var line = new List<string>();
            foreach (var (id, name) in players)
            {
                ids.Add(id);
                line.Add($"[{ids.Count}] {name}");
                if (line.Count < PlayersPerLine && ids.Count < players.Count) continue;
                a.Reply(string.Join("   ", line));
                line.Clear();
            }
            Lists.Show(a.SteamId, verb, ids, Time.unscaledTime);
            if (ids.Count == 0) a.Reply(L.T(verb == RemoveVerb ? "remove.nobody" : "list.nobody_online"));
            else a.Reply(L.T(verb == RemoveVerb ? "remove.usage" : verb == OwnerVerb ? "owner.usage" : "add.usage"));
        }

        private static List<(ulong Id, string Name)> OthersOnline(ulong me)
        {
            var players = new List<(ulong, string)>();
            foreach (var (id, name) in Upkeep.OnlinePlayers())
            {
                if (id == me || !Identity.IsValidSteamId(id)) continue;
                var human = SenderContext.CharacterOf(id);
                players.Add((id, human != null ? Identity.NameOf(human) : Claim.CleanName(name) ?? World.NameOf(id)));
            }
            return players;
        }

        private static List<(ulong Id, string Name)> RelatedPlayers(ulong me)
        {
            var players = new List<(ulong Id, string Name)>();
            void Add(ulong id, string name, Role role)
            {
                if (Identity.IsValidSteamId(id) && !players.Exists(p => p.Id == id)) players.Add((id, $"{name} ({L.RoleShort(null, role)})"));
            }
            foreach (var f in Plugin.Store.Friends.Of(me)) Add(f, World.NameOf(f), Role.Friend);
            foreach (var c in Plugin.Store.Index.Claims)
                if (c.OwnerId == me) foreach (var m in c.Members) Add(m.SteamId, m.Name, Role.Guest);
            foreach (var c in Plugin.Store.Index.Claims)
                if (c.OwnerId != me && c.FindMember(me) != null) Add(c.OwnerId, c.OwnerName, Role.Owner);
            return players;
        }

        private static void Remove(Actor a, string playerText)
        {
            if (!Identity.IsValidSteamId(a.SteamId)) { a.Reply(L.T("need_character")); return; }
            if (playerText.Length == 0) { ShowPlayers(a, RemoveVerb); return; }
            if (IsSelf(a, playerText)) { a.Reply(L.T("remove.self")); return; }
            if (!ResolvePlayer(a, RemoveVerb, null, playerText, out ulong id, out string name, RelatedNames(a.SteamId))) return;
            if (!Related(a.SteamId, id)) { a.Reply(L.T("remove.not_member", ("player", name))); return; }
            bool friends = Part(a.SteamId, a.Name, id, name);
            a.Reply(L.T("remove.done", ("player", name)) + (friends ? " " + L.T("release.edge", ("player", name)) : ""));
            Notify.Tell(id, L.T("remove.notify", ("by", a.Name)) + (friends ? " " + L.T("release.edge", ("player", a.Name)) : ""));
        }

        private static bool Part(ulong x, string xName, ulong y, string yName)
        {
            bool friends = Plugin.Store.Friends.Are(x, y);
            Plugin.Store.SetFriends(x, y, false);
            Plugin.Store.Batch(list => RemoveEntries(list, x, y));
            Invites.Drop(x, y);
            ClaimActions.ReleaseBetween(x, y);
            Plugin.Log.LogInfo($"{xName} ({x}) and {yName} ({y}) parted" + (friends ? " – they were friends." : "."));
            return friends;
        }

        private static bool RemoveEntries(List<Claim> claims, ulong x, ulong y)
        {
            bool any = false;
            foreach (var c in claims)
            {
                if (c.OwnerId == x) any |= c.Members.RemoveAll(m => m.SteamId == y) > 0;
                else if (c.OwnerId == y) any |= c.Members.RemoveAll(m => m.SteamId == x) > 0;
            }
            return any;
        }

        private static bool Related(ulong x, ulong y)
        {
            if (Plugin.Store.Friends.Are(x, y)) return true;
            foreach (var c in Plugin.Store.Index.Claims)
                if ((c.OwnerId == x && c.FindMember(y) != null) || (c.OwnerId == y && c.FindMember(x) != null)) return true;
            return false;
        }

        private static List<(ulong Id, string Name)> RelatedNames(ulong player)
        {
            var names = new List<(ulong, string)>();
            foreach (var c in Plugin.Store.Index.Claims)
            {
                if (c.OwnerId == player) foreach (var m in c.Members) names.Add((m.SteamId, m.Name));
                else if (c.FindMember(player) != null) names.Add((c.OwnerId, c.OwnerName));
            }
            return names;
        }

        private static bool IsSelf(Actor a, string text)
        {
            string clean = Claim.CleanName(text) ?? text, own = Claim.CleanName(a.Name) ?? a.Name;
            return string.Equals(clean, own, StringComparison.OrdinalIgnoreCase)
                || (ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) && id == a.SteamId);
        }

        private static void Rename(Actor a, string newName)
        {
            var claim = Manageable(a);
            if (claim == null) return;
            string clean = Claim.CleanName(newName);
            if (clean == null) { a.Reply(L.T("name.usage", ("max", Claim.MaxNameLength))); return; }
            var other = Plugin.Store.Index.FindByName(clean);
            if (other != null && other.Id != claim.Id) { a.Reply(L.T("name.taken", ("name", clean))); return; }
            Plugin.Store.Update(claim.Id, c => c.Name = clean);
            a.Reply(L.T("name.done", ("name", clean)));
        }

        private const string ServerWord = "server";

        private static void Transfer(Actor a, string playerText, bool admin)
        {
            if (playerText.Length == 0) { ShowPlayers(a, OwnerVerb); return; }
            if (string.Equals(playerText.Trim(), ServerWord, StringComparison.OrdinalIgnoreCase)) { ToCommunity(a, admin); return; }
            var claim = Here(a) ?? OnlyOwned(a);
            if (claim == null) { a.Reply(L.T("owner.need_inside")); return; }
            if (!MayManage(a, claim, admin)) { a.Reply(OnlyOwner(a, claim, "owner.only_owner")); return; }
            if (!ResolvePlayer(a, OwnerVerb, claim, playerText, out ulong id, out string name)) return;
            if (id == claim.OwnerId) { a.Reply(L.T("owner.already", ("player", name))); return; }
            if (!ClaimActions.CanFound(id)) { a.Reply(L.T("owner.limit", ("player", name), ("max", ClaimActions.MaxClaims))); return; }
            var invite = new Invitations.Invite { Player = id, Name = name, ClaimId = claim.Id, From = a.SteamId, Role = Role.Owner, OwnerThen = claim.OwnerId };
            if (!Send(a, invite)) return;
            Notify.Popup(id, Texts.Handover(a.Name, claim, ClaimActions.MaxClaims, InviteMinutes));
            a.Reply(L.T("owner.sent", ("player", name), ("min", InviteMinutes)));
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) offered {claim.DisplayName} to {name} ({id}).");
        }

        private static void ToCommunity(Actor a, bool admin)
        {
            if (!admin && !Identity.IsAdminId(a.SteamId)) { a.Reply(L.T("owner.server_admin_only")); return; }
            var claim = Here(a) ?? OnlyOwned(a);
            if (claim == null) { a.Reply(L.T("owner.need_inside")); return; }
            if (claim.IsServerOwned) { a.Reply(L.T("owner.server_already", ("claim", claim.DisplayName))); return; }
            if (claim.OwnerId != a.SteamId) { a.Reply(L.T("owner.server_own_only", ("owner", claim.OwnerName))); return; }
            if (!Identity.IsServerAdmin(a.SteamId)) { a.Reply(L.T("owner.server_rights")); return; }
            string claimName = claim.DisplayName;
            Plugin.Store.Update(claim.Id, c =>
            {
                c.OwnerId = Claim.ServerOwner;
                c.Members.Clear();
                c.Incidents.Clear();
                c.AbsentMinutes = 0;
            });
            int moved = ClaimActions.NewOwner(claim.Id, claimName, a.SteamId, Claim.ServerOwner, L.T("server.owner"));
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) gave {claimName} to the server ({moved} structure(s)).");
            a.Reply(L.T("owner.server_done", ("claim", claimName)));
        }

        private static bool MayManage(Actor a, Claim claim, bool admin) =>
            admin || (claim.PermissionsOf(a.SteamId) & Permission.Manage) != 0;

        private static string OnlyOwner(Actor a, Claim claim, string key)
        {
            if (!claim.IsServerOwned) return L.T(key, ("owner", claim.OwnerName));
            return Identity.IsAdminId(a.SteamId) && !Identity.IsServerAdmin(a.SteamId)
                ? L.T("owner.server_rights")
                : L.T("server.admins_only", ("claim", claim.DisplayName));
        }

        private static void Delete(Actor a, string target, bool admin)
        {
            Claim claim;
            if (target.Length > 0)
            {
                if (!admin) { a.Reply(L.T("delete.admin_only")); return; }
                claim = FindForAdmin(a, target);
                if (claim == null) return;
            }
            else
            {
                claim = Here(a) ?? AbandonedHere(a) ?? OnlyOwned(a);
                if (claim == null) { a.Reply(L.T("delete.need_inside")); return; }
                if (!MayManage(a, claim, admin)) { a.Reply(OnlyOwner(a, claim, "delete.only_owner")); return; }
            }
            Markers.DestroyBeacon(claim.MarkerId);
            Plugin.Store.Remove(claim.Id);
            a.Reply(L.T("delete.done", ("claim", claim.DisplayName)));
        }

        private static void List(Actor a)
        {
            var claims = Plugin.Store.Index.Claims;
            if (claims.Count == 0) { a.Reply(L.T("list.none")); return; }
            a.Reply(L.T("list.count", ("count", claims.Count)));
            foreach (var c in claims)
                foreach (var line in Describe(c)) a.Reply(line);
        }

        private static IEnumerable<string> Describe(Claim c)
        {
            string state = c.IsActive ? "" : L.T("describe.abandoned");
            string line = L.T("describe.line", ("claim", c.DisplayName), ("state", state), ("owner", c.OwnerName),
                ("w", $"{c.Width:0}"), ("d", $"{c.Depth:0}")) +
                L.T("describe.reach", ("n", $"{c.Reach(Side.North):0}"), ("e", $"{c.Reach(Side.East):0}"),
                    ("s", $"{c.Reach(Side.South):0}"), ("west", $"{c.Reach(Side.West):0}"), ("anchor", L.Anchor));
            yield return line;
            if (c.IsServerOwned) { yield return "  " + L.T("server.rules"); yield break; }
            var friends = new List<string>();
            foreach (var f in c.Friends.Of(c.OwnerId)) friends.Add(World.NameOf(f));
            var guests = new List<string>();
            foreach (var m in c.Members) guests.Add(m.Name);
            yield return L.T("describe.friends", ("list", friends.Count > 0 ? string.Join(", ", friends) : "-"));
            yield return L.T("describe.guests", ("list", guests.Count > 0 ? string.Join(", ", guests) : "-"));
        }

        private static Claim Here(Actor a)
        {
            if (!a.HasPosition) return null;
            var p = a.Position;
            return Plugin.Store.Index.At(p.x, p.z);
        }

        private static Claim AbandonedHere(Actor a)
        {
            if (!a.HasPosition) return null;
            var p = a.Position;
            return Plugin.Store.Index.AbandonedAt(p.x, p.z);
        }

        private static Claim OnlyOwned(Actor a)
        {
            var owned = Plugin.Store.Index.OwnedBy(a.SteamId);
            return owned.Count == 1 ? owned[0] : null;
        }

        private static Claim NearestOwned(Actor a)
        {
            Claim best = null;
            float bestDistance = float.MaxValue;
            var p = a.Position;
            foreach (var c in Plugin.Store.Index.OwnedBy(a.SteamId))
            {
                float d = c.Bounds.DistanceTo(p.x, p.z);
                if (d < bestDistance) { best = c; bestDistance = d; }
            }
            return best;
        }

        private static Claim Manageable(Actor a)
        {
            var claim = Here(a) ?? OnlyOwned(a);
            if (claim == null)
            {
                a.Reply(L.T("manage.need_inside"));
                return null;
            }
            if (MayManage(a, claim, Identity.IsAdmin(a))) return claim;
            a.Reply(OnlyOwner(a, claim, "manage.only_owner"));
            return null;
        }

        private static Claim FindForAdmin(Actor a, string text)
        {
            var index = Plugin.Store.Index;
            text = Claim.CleanName(text) ?? text;
            var byName = index.FindByName(text);
            if (byName != null) return byName;
            var found = new List<Claim>();
            ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id);
            foreach (var c in index.Claims)
                if (c.OwnerId == id || string.Equals(c.OwnerName, text, StringComparison.OrdinalIgnoreCase)) found.Add(c);
            if (found.Count == 1) return found[0];
            if (found.Count > 1) { a.Reply(L.T("admin.many", ("text", text), ("count", found.Count))); return null; }
            a.Reply(L.T("admin.none", ("text", text)));
            return null;
        }

        private static bool ResolvePlayer(Actor a, string verb, Claim claim, string text, out ulong id, out string name,
            IEnumerable<(ulong Id, string Name)> extra = null)
        {
            id = 0;
            name = text;
            if (string.IsNullOrWhiteSpace(text)) { a.Reply(L.T("resolve.empty")); return false; }
            text = Claim.CleanName(text) ?? text;

            var matches = new Dictionary<ulong, string>();
            foreach (var h in Human.AllHumans)
            {
                if (h == null) continue;
                ulong hid = Identity.SteamIdOf(h);
                string hname = Identity.NameOf(h);
                if (Identity.IsValidSteamId(hid) && string.Equals(hname, text, StringComparison.OrdinalIgnoreCase))
                    matches[hid] = hname;
            }
            if (claim != null)
                foreach (var m in claim.Members)
                    if (string.Equals(m.Name, text, StringComparison.OrdinalIgnoreCase) && !matches.ContainsKey(m.SteamId))
                        matches[m.SteamId] = m.Name;
            if (extra != null)
                foreach (var (eid, ename) in extra)
                    if (string.Equals(ename, text, StringComparison.OrdinalIgnoreCase) && Identity.IsValidSteamId(eid) && !matches.ContainsKey(eid))
                        matches[eid] = ename;
            foreach (var known in Plugin.Players.FindByName(text))
                if (Identity.IsValidSteamId(known.SteamId) && !matches.ContainsKey(known.SteamId))
                    matches[known.SteamId] = known.Name;

            if (matches.Count == 1)
            {
                foreach (var kv in matches) { id = kv.Key; name = kv.Value; }
                return true;
            }
            if (matches.Count > 1)
            {
                a.Reply(L.T("resolve.several", ("text", text)));
                return false;
            }
            if (verb != null && NumberedLists.IsNumber(text))
            {
                if (!Lists.TryPick(a.SteamId, verb, text, Time.unscaledTime, out id)) { ShowPlayers(a, verb); return false; }
                name = claim?.FindMember(id)?.Name ?? World.NameOf(id);
                return true;
            }
            if (ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && Identity.IsValidSteamId(id))
            {
                name = claim?.FindMember(id)?.Name ?? World.NameOf(id);
                return true;
            }
            a.Reply(L.T("resolve.none", ("text", text)));
            return false;
        }
    }
}
