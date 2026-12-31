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
        private const string ServerWord = "server";
        private const int PeoplePerLine = 5;
        private static readonly float[] RemindAfter = { 20f, 120f };

        private static readonly Invitations Invites = new Invitations();
        private static readonly NumberedLists Lists = new NumberedLists();

        private static int InviteMinutes => Mathf.RoundToInt(Invitations.ValidFor / 60f);

        public static void Reset()
        {
            Invites.Clear();
            Lists.Clear();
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
                string rest = args.Length > 1 ? string.Join(" ", args, 1, args.Length - 1).Trim() : string.Empty;
                bool admin = Identity.IsAdmin(actor);
                if (verb.StartsWith("help"))
                {
                    Help(actor, admin, int.TryParse(verb.Length > 4 ? verb.Substring(4) : rest, out int page) ? page : 1);
                    return;
                }
                if (verb != "pin" && Pins.IsLocked(actor.SteamId))
                {
                    actor.Reply(L.T("cmd.locked"));
                    return;
                }
                switch (verb)
                {
                    case "check": case "show": Check(actor); break;
                    case "friend": case "freund": case "guest": case "gast": case "add": Add(actor, verb, rest); break;
                    case "yes": Yes(actor); break;
                    case "remove": Remove(actor, rest); break;
                    case "find": FindDerelict(actor); break;
                    case "take": Take(actor); break;
                    case "name": Rename(actor, rest); break;
                    case "owner": Transfer(actor, rest, admin); break;
                    case "delete": Delete(actor, rest, admin); break;
                    case "pin": Pins.Command(actor, rest, admin, text => FindPerson(actor, "pin", text, guess: false)); break;
                    case "info": Info(actor, rest, admin); break;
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

        private static void Check(Actor a)
        {
            if (!a.HasPosition) { a.Reply(L.T("need_character")); return; }
            BorderDisplay.ShowNear(a.SteamId);
            var here = Here(a);
            if (here != null)
            {
                a.Reply(L.T("eval.inside", ("claim", here.DisplayName)) + " " + L.T("info.you", ("role", L.RoleOn(here, here.RoleOf(a.SteamId)))).Trim());
                return;
            }
            var result = ClaimActions.Evaluate(a.SteamId, a.Name, a.Position, 0);
            if (!result.Success)
            {
                a.Reply(result.Ask != 0 ? result.Message : L.T("check.no", ("reason", result.Message + (result.Hint != null ? " " + result.Hint : ""))));
                return;
            }
            if (!result.Claim.IsActive)
            {
                a.Reply(result.Claim.AnchorId != 0
                    ? L.T("check.abandoned_take", ("message", result.Message))
                    : L.T("check.abandoned_build", ("message", result.Message), ("anchor", L.Anchor)));
                return;
            }
            a.Reply(L.T("check.ok_size", ("anchor", L.Anchor), ("w", $"{result.Claim.Width:0}"), ("d", $"{result.Claim.Depth:0}")));
            if (result.Note != null) a.Reply(result.Note);
        }

        private static void Add(Actor a, string verb, string rest)
        {
            if (!Identity.IsValidSteamId(a.SteamId)) { a.Reply(L.T("need_character")); return; }
            var role = ChatWords.WhoAsWhat(verb, rest, out string text);
            if (role == Role.None && text.Length == 0) { ShowPeople(a, "add", null, OthersOnline(a)); return; }
            bool guest = role == Role.Guest;
            var here = Here(a);
            if (guest && here != null && !here.IsServerOwned && Plugin.Store.Index.OwnedBy(a.SteamId).Count == 0)
            {
                a.Reply(OnlyOwner(a, here, "manage.only_owner"));
                return;
            }
            ulong id = text.Length > 0 ? FindPerson(a, guest ? "guest" : "friend", text) : SomeoneNear(a, guest);
            if (id == 0) return;
            if (id == a.SteamId) a.Reply(L.T("add.self"));
            else if (Plugin.Store.Friends.Are(a.SteamId, id)) a.Reply(L.T(guest ? "guest.is_friend" : "add.already", ("player", World.NameOf(id))));
            else if (guest) AddGuest(a, id);
            else OfferFriendship(a, id);
        }

        private static void AddGuest(Actor a, ulong id)
        {
            string name = World.NameOf(id);
            bool added = Plugin.Store.AddGuest(a.SteamId, id);
            a.Reply(L.T("guest.done", ("player", name)));
            foreach (var c in Plugin.Store.Index.OwnedBy(a.SteamId))
                if (c.RoleOf(id) == Role.Builder) a.Reply(L.T("guest.is_builder", ("claim", c.DisplayName), ("player", name)));
            if (!added) return;
            Notify.Tell(id, L.T("guest.notify", ("by", a.Name)));
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) made {name} ({id}) a guest.");
        }

        private static void OfferFriendship(Actor a, ulong id)
        {
            var theirs = Invites.Open(a.SteamId, Time.unscaledTime);
            if (theirs != null && theirs.From == id && theirs.Role == Role.Friend) { Yes(a); return; }
            string name = World.NameOf(id);
            var invite = new Invitations.Invite { Player = id, Name = name, From = a.SteamId, Role = Role.Friend };
            if (!Send(a, invite, L.T("invite.title", ("player", a.Name)))) return;
            Notify.Popup(id, Texts.Invitation(a.Name, InviteMinutes));
            a.Reply(L.T("invite.sent", ("player", name)));
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) offered {name} ({id}) a friendship.");
        }

        private static bool Send(Actor a, Invitations.Invite invite, string title)
        {
            if (!Notify.IsHere(invite.Player)) { a.Reply(L.T("add.offline", ("player", invite.Name))); return false; }
            float now = Time.unscaledTime;
            if (!Invites.Add(invite, now))
            {
                int left = Mathf.Max(1, Mathf.CeilToInt((Invites.Open(invite.Player, now).Until - now) / 60f));
                a.Reply(L.T("add.pending", ("player", invite.Name), ("min", left)));
                return false;
            }
            Remind(invite, title);
            return true;
        }

        private static void Remind(Invitations.Invite invite, string title)
        {
            foreach (float seconds in RemindAfter)
                SenderContext.Later(seconds, () =>
                {
                    if (Invites.Open(invite.Player, Time.unscaledTime) == invite) Notify.Chat(invite.Player, title + " " + L.T("invite.accept"));
                });
        }

        public static bool AskFor(ulong player, ulong owner, long anchorId)
        {
            string name = World.NameOf(player), from = World.NameOf(owner);
            var invite = new Invitations.Invite { Player = player, Name = name, From = owner, Role = Role.Builder, AnchorId = anchorId };
            if (!Invites.Add(invite, Time.unscaledTime)) return false;
            Remind(invite, L.T("shared.title", ("player", from)));
            Notify.Popup(player, Texts.SharedQuestion(from, InviteMinutes));
            Plugin.Log.LogInfo($"Asked {name} ({player}) whether {from} ({owner}) may register the base that {name} built.");
            return true;
        }

        private static void Yes(Actor a)
        {
            var invite = Invites.Accept(a.SteamId, Time.unscaledTime);
            if (invite == null)
            {
                if (!Agreement.AskAgain(a.SteamId)) a.Reply(L.T("yes.none", ("min", InviteMinutes)));
                return;
            }
            if (invite.Role == Role.Owner) { AcceptHandover(a, invite); return; }
            if (invite.Role == Role.Builder)
            {
                bool registered = Agreement.Accept(a.SteamId, invite.AnchorId, out var shared);
                a.Reply(registered ? ClaimActions.SharedNotice(shared) : L.T("yes.none", ("min", InviteMinutes)));
                return;
            }

            ulong from = invite.From;
            string fromName = World.NameOf(from);
            Plugin.Store.SetFriends(a.SteamId, from, true);
            Invites.Drop(a.SteamId, from);
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) accepted: friends with {fromName} ({from}) now.");
            a.Reply(L.T("friends.done", ("player", fromName)));
            Notify.Tell(from, L.T("friends.done", ("player", a.Name)));
            foreach (var c in ClaimActions.RefitBetween(a.SteamId, from))
                Notify.Tell(c.OwnerId, L.T("add.refit", ("claim", c.DisplayName), ("player", c.OwnerId == from ? a.Name : fromName),
                    ("w", $"{c.Width:0}"), ("d", $"{c.Depth:0}")));
            Agreement.Review();
        }

        private static void Remove(Actor a, string text)
        {
            if (!Identity.IsValidSteamId(a.SteamId)) { a.Reply(L.T("need_character")); return; }
            var related = new List<ulong>(Relations(a.SteamId).Keys);
            if (related.Count == 0) { a.Reply(L.T("remove.nobody")); return; }
            if (text.Length == 0) { ShowPeople(a, "remove", null, related); return; }
            ulong id = FindPerson(a, "remove", text, related.ConvertAll(r => (r, World.NameOf(r), Online.Contains(r))), related, guess: true);
            if (id == 0) return;

            string name = World.NameOf(id);
            bool friends = Plugin.Store.Friends.Are(a.SteamId, id);
            Plugin.Store.SetFriends(a.SteamId, id, false);
            Invites.Drop(a.SteamId, id);
            var stays = new List<string>();
            bool mine = ClaimActions.Separate(a.SteamId, id, stays), theirs = ClaimActions.Separate(id, a.SteamId, stays);
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) and {name} ({id}) parted" + (friends ? " – they were friends" : "") +
                               (stays.Count > 0 ? $"; co-builders as before on {string.Join(", ", stays)}." : "."));
            string claims = string.Join(", ", stays);
            a.Reply((claims.Length > 0 ? L.T("remove.stays", ("player", name), ("claim", claims)) : L.T("remove.done", ("player", name))) +
                    (theirs ? " " + L.T("release.edge", ("player", name)) : ""));
            Notify.Tell(id, (claims.Length > 0 ? L.T("remove.stays", ("player", a.Name), ("claim", claims)) : L.T("remove.notify", ("by", a.Name))) +
                    (mine ? " " + L.T("release.edge", ("player", a.Name)) : ""));
        }

        private static Dictionary<ulong, string> Relations(ulong me)
        {
            var relations = new Dictionary<ulong, string>();
            void Add(IEnumerable<ulong> ids, string label)
            {
                foreach (var id in ids)
                    if (id != me && Identity.IsValidSteamId(id) && !relations.ContainsKey(id)) relations[id] = label;
            }
            var people = Plugin.Store.Friends;
            var claims = new List<Claim>(Plugin.Store.Index.Claims);
            var mine = claims.FindAll(c => c.OwnerId == me);
            Add(people.Of(me), L.RoleShort(null, Role.Friend));
            foreach (var c in mine) Add(c.Builders, L.RoleShort(null, Role.Builder));
            Add(claims.FindAll(c => c.Builders.Contains(me)).ConvertAll(c => c.OwnerId), L.T("list.shared"));
            Add(people.GuestsOf(me), L.RoleShort(null, Role.Guest));
            foreach (var c in mine) Add(c.GuestIds(), L.RoleShort(null, Role.Guest));
            Add(people.HostsOf(me), L.T("list.host"));
            Add(claims.FindAll(c => c.FindMember(me) != null).ConvertAll(c => c.OwnerId), L.T("list.host"));
            return relations;
        }

        private static ulong FindPerson(Actor a, string verb, string text, bool guess = true) =>
            FindPerson(a, verb, text, Everyone(), OthersOnline(a), guess);

        private static ulong FindPerson(Actor a, string verb, string text, List<(ulong Id, string Name, bool Online)> people, List<ulong> others, bool guess)
        {
            ulong picked = Lists.Pick(a.SteamId, text, Time.unscaledTime);
            if (picked != 0 && people.Exists(p => p.Id == picked)) return picked;
            var found = NameSearch.Exact(text, people);
            if (found.Count == 0) found = NameSearch.Similar(text, people.FindAll(p => p.Id != a.SteamId));
            else guess = true;
            if (found.Count == 1 && guess) return found[0];
            if (found.Count > 0) ShowPeople(a, verb, found.Count > 1 ? L.T("resolve.which") : null, found);
            else ShowPeople(a, verb, L.T("resolve.nobody", ("text", text)), others);
            return 0;
        }

        private static ulong SomeoneNear(Actor a, bool guest)
        {
            var others = OthersOnline(a);
            var near = others.FindAll(id => IsNear(a, id) && !Plugin.Store.Friends.Are(a.SteamId, id) && !(guest && Plugin.Store.Friends.IsGuest(a.SteamId, id)));
            if (near.Count == 1) return near[0];
            ShowPeople(a, guest ? "guest" : "friend", near.Count > 0 ? L.T("resolve.which") : null, near.Count > 0 ? near : others);
            return 0;
        }

        private static bool IsNear(Actor a, ulong id)
        {
            var human = SenderContext.CharacterOf(id);
            if (human == null || Identity.IsBody(human)) return false;
            var p = human.Position;
            return Distance(a, id) <= ClaimGeometry.Zone || Plugin.Store.Index.OwnedBy(a.SteamId).Exists(c => c.Near(p.x, p.z, ClaimGeometry.Zone));
        }

        private static float Distance(Actor a, ulong id)
        {
            var human = a.HasPosition ? SenderContext.CharacterOf(id) : null;
            return human != null ? Vector3.Distance(human.Position, a.Position) : float.MaxValue;
        }

        private static List<ulong> OthersOnline(Actor a)
        {
            var others = new List<ulong>();
            foreach (var (id, _) in Upkeep.OnlinePlayers())
                if (id != a.SteamId && Identity.IsValidSteamId(id)) others.Add(id);
            others.Sort((x, y) => Distance(a, x).CompareTo(Distance(a, y)));
            return others;
        }

        private static List<(ulong Id, string Name, bool Online)> Everyone()
        {
            var people = new List<(ulong, string, bool)>();
            void Add(ulong id, string name)
            {
                if (Identity.IsValidSteamId(id) && !string.IsNullOrEmpty(name)) people.Add((id, name, Online.Contains(id)));
            }
            foreach (var (id, name) in Upkeep.OnlinePlayers()) Add(id, Claim.CleanName(name));
            foreach (var human in Human.AllHumans)
                if (human != null) Add(Identity.SteamIdOf(human), Identity.NameOf(human));
            foreach (var known in Plugin.Players.All) Add(known.SteamId, known.Name);
            return people;
        }

        private static void ShowPeople(Actor a, string verb, string headline, List<ulong> ids)
        {
            if (headline != null) a.Reply(headline);
            if (ids.Count == 0) { a.Reply(L.T("list.nobody_online")); return; }
            var relations = Relations(a.SteamId);
            var labels = new List<string>();
            foreach (var id in ids) labels.Add($"[{labels.Count + 1}] {Label(id, ids, relations)}");
            for (int i = 0; i < labels.Count; i += PeoplePerLine)
                a.Reply(string.Join("   ", labels.GetRange(i, Math.Min(PeoplePerLine, labels.Count - i))));
            foreach (var usage in verb == "add" ? new[] { "friend", "guest" } : new[] { verb }) a.Reply(L.T("usage." + usage));
            Lists.Show(a.SteamId, ids, Time.unscaledTime);
        }

        private static string Label(ulong id, List<ulong> shown, Dictionary<ulong, string> relations)
        {
            string name = World.NameOf(id), letters = NameSearch.Letters(name);
            var marks = new List<string>();
            if (shown.Exists(other => other != id && NameSearch.Letters(World.NameOf(other)) == letters)) marks.Add(id.ToString());
            if (relations.TryGetValue(id, out string relation)) marks.Add(relation);
            if (!Online.Contains(id)) marks.Add(L.T("list.offline"));
            return marks.Count > 0 ? $"{name} ({string.Join(", ", marks)})" : name;
        }

        private static void FindDerelict(Actor a)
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
            Notify.Popup(a.SteamId, Texts.Created(result, Texts.PinTipFor(a.SteamId)));
            BorderDisplay.ShowClaim(a.SteamId, result.Claim);
        }

        private static void Rename(Actor a, string newName)
        {
            var claim = Here(a) ?? OnlyOwned(a);
            if (claim == null) { a.Reply(L.T("manage.need_inside")); return; }
            if (!MayManage(a, claim, Identity.IsAdmin(a))) { a.Reply(OnlyOwner(a, claim, "manage.only_owner")); return; }
            string clean = Claim.CleanName(newName);
            if (clean == null) { a.Reply(L.T("name.usage", ("max", Claim.MaxNameLength))); return; }
            var other = Plugin.Store.Index.FindByName(clean);
            if (other != null && other.Id != claim.Id) { a.Reply(L.T("name.taken", ("name", clean))); return; }
            Plugin.Store.Update(claim.Id, c => c.Name = clean);
            a.Reply(L.T("name.done", ("name", clean)));
        }

        private static void Transfer(Actor a, string text, bool admin)
        {
            if (text.Length == 0) { ShowPeople(a, "owner", null, OthersOnline(a)); return; }
            if (text.Equals(ServerWord, StringComparison.OrdinalIgnoreCase)) { ToCommunity(a, admin); return; }
            var claim = Here(a) ?? OnlyOwned(a);
            if (claim == null) { a.Reply(L.T("owner.need_inside")); return; }
            if (!MayManage(a, claim, admin)) { a.Reply(OnlyOwner(a, claim, "owner.only_owner")); return; }
            ulong id = FindPerson(a, "owner", text, guess: false);
            if (id == 0) return;
            string name = World.NameOf(id);
            if (id == claim.OwnerId) { a.Reply(L.T("owner.already", ("player", name))); return; }
            if (!ClaimActions.CanFound(id)) { a.Reply(L.T("owner.limit", ("player", name), ("max", ClaimActions.MaxClaims))); return; }
            var invite = new Invitations.Invite { Player = id, Name = name, ClaimId = claim.Id, From = a.SteamId, Role = Role.Owner, OwnerThen = claim.OwnerId };
            if (!Send(a, invite, L.T("handover.title", ("player", a.Name), ("claim", claim.DisplayName)))) return;
            Notify.Popup(id, Texts.Handover(a.Name, claim, ClaimActions.MaxClaims, InviteMinutes));
            a.Reply(L.T("owner.sent", ("player", name), ("min", InviteMinutes)));
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) offered {claim.DisplayName} to {name} ({id}).");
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
                c.Members.Clear();
                c.Builders.Remove(a.SteamId);
                c.OwnerId = a.SteamId;
                c.OwnerName = name;
            });
            ClaimActions.NewOwner(claim.Id, claimName, oldOwner, a.SteamId, name, claim.Builders);
            Plugin.Log.LogInfo($"{name} ({a.SteamId}) accepted: owner of {claimName} now (was {oldName}, {oldOwner}).");
            bool community = oldOwner == Claim.ServerOwner;
            a.Reply(community ? L.T("owner.notify_server", ("claim", claimName)) : L.T("owner.notify", ("old", oldName), ("claim", claimName)));
            string done = community
                ? L.T("owner.done_server", ("claim", claimName), ("player", name))
                : L.T("owner.done", ("claim", claimName), ("player", name), ("old", oldName));
            if (invite.From != a.SteamId) Notify.Tell(invite.From, done);
            if (oldOwner != invite.From) Notify.Tell(oldOwner, done);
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
                c.Builders.Clear();
                c.Incidents.Clear();
                c.AbsentMinutes = 0;
            });
            int moved = ClaimActions.NewOwner(claim.Id, claimName, a.SteamId, Claim.ServerOwner, L.T("server.owner"), claim.Builders);
            Plugin.Log.LogInfo($"{a.Name} ({a.SteamId}) gave {claimName} to the server ({moved} structure(s)).");
            a.Reply(L.T("owner.server_done", ("claim", claimName)));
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
            if (claim.IsActive) a.Reply(claim.IsServerOwned ? L.T("info.server") : L.T("info.expiry", ("days", Math.Max(1, Plugin.Settings.ClaimExpiryDays.Value))));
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
            yield return L.T("describe.line", ("claim", c.DisplayName), ("state", state), ("owner", c.OwnerName),
                ("w", $"{c.Width:0}"), ("d", $"{c.Depth:0}")) +
                L.T("describe.reach", ("n", $"{c.Reach(Side.North):0}"), ("e", $"{c.Reach(Side.East):0}"),
                    ("s", $"{c.Reach(Side.South):0}"), ("west", $"{c.Reach(Side.West):0}"), ("anchor", L.Anchor));
            if (c.IsServerOwned) { yield return "  " + L.T("server.rules"); yield break; }
            if (c.Builders.Count > 0) yield return L.T("describe.builders", ("list", Texts.Names(c.Builders)));
            yield return L.T("describe.friends", ("list", Texts.Names(c.Friends.Of(c.OwnerId)) ?? "-"));
            yield return L.T("describe.guests", ("list", Texts.Names(c.GuestIds()) ?? "-"));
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
    }
}
