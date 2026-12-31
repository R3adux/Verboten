using System;
using System.Collections.Generic;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Texts
    {
        private static string A => L.Anchor;

        private static float LandingDistance
        {
            get
            {
                var zones = World.LandingZones();
                return zones.Count > 0 ? zones[0].ClaimRadius : 40f;
            }
        }

        public static IEnumerable<string> JoinLines(int abandoned)
        {
            yield return L.T("join.rules");
            yield return L.T("join.commands");
            if (abandoned > 0) yield return L.T("join.abandoned", ("count", abandoned));
        }

        public static string Welcome(int abandoned) => Join(
            $"<b><{Good}>" + L.T("welcome.title") + "</color></b>",
            L.T("welcome.benefit", ("anchor", A)),
            $"<b><{Danger}>" + L.T("join.rules") + "</color></b>",
            L.T("welcome.commands"),
            abandoned > 0 ? L.T("join.abandoned", ("count", abandoned)) : null);

        public static string FirstStart(List<Claim> claims, List<string> remarks)
        {
            bool any = claims.Count > 0;
            var title = new List<string> { $"<b><{(any ? Good : Accent)}>" + L.T(any ? "first.title" : "first.title_none") + "</color></b>" };
            foreach (var c in claims)
                title.Add(L.T("first.claim", ("w", $"{c.Width:0}"), ("d", $"{c.Depth:0}"), ("anchor", A), ("x", $"{c.AnchorX:0}"), ("z", $"{c.AnchorZ:0}")));
            var parts = new List<string> { string.Join("\n", title) };
            if (any) parts.Add(L.T("first.meaning"));
            parts.AddRange(remarks);
            parts.Add((any ? L.T("first.show") + "\n" + L.T("created.share") + "\n" : "") + L.T("more"));
            return Join(parts.ToArray());
        }

        public static string PinTipFor(ulong steamId)
        {
            var client = Notify.ClientOf(steamId);
            if (client == null || SenderContext.IsVerifiedConnection(client.connectionId, steamId) || Pins.HasPin(steamId) || Identity.IsAdminId(steamId)) return null;
            return L.T("pin.tip", ("max", Pin.MaxLength));
        }

        public static string Created(ClaimActions.Result result, string pinTip) => Join(
            $"<b><{Good}>" + L.T(result.TookOver ? "takenover.title" : "created.title", ("claim", result.Claim.DisplayName)) + "</color></b>\n" +
            L.T("created.size", ("w", $"{result.Claim.Width:0}"), ("d", $"{result.Claim.Depth:0}")),
            SharedWith(result.Claim),
            L.T("created.share") + "\n" +
            L.T("more"),
            result.Note,
            pinTip);

        public static string SharedWith(Claim claim) =>
            claim.Builders.Count > 0 ? L.T("created.shared", ("players", Names(claim.Builders, MostNames))) : null;

        public static string SharedQuestion(string from, int minutes) => Join(
            $"<b><{Accent}>" + L.T("shared.title", ("player", from)) + "</color></b>",
            L.T("shared.question", ("min", minutes), ("player", from), ("anchor", A)));

        public static string Help(ulong me, Claim mine, Role myRole, bool admin, int page, SiteMap.Mark[,] map = null)
        {
            var parts = new List<string> { Title(L.T("help.window_title")) };
            if (page <= 1)
            {
                if (Identity.IsValidSteamId(me)) parts.Add(Property(me, mine, myRole));
                parts.Add(Heading("help.h_commands") + "\n" + L.T("help.commands"));
                if (map != null) parts.Add(Map(map));
                parts.Add(Remark("help.next"));
                return Window(parts);
            }
            parts.Add(Heading("help.h_roles") + "\n" + L.T("help.roles"));
            parts.Add(Heading("help.h_size") + "\n" + L.T("help.size", ("anchor", A), ("max", L.MaxSize), ("count", ClaimActions.MaxClaims),
                ("landing", $"{LandingDistance:0}"), ("gap", $"{ClaimGeometry.Gap:0}")));
            parts.Add(Heading("help.h_expiry") + "\n" + L.T("help.expiry", ("days", Math.Max(1, Plugin.Settings.ClaimExpiryDays.Value))));
            parts.Add(Heading("help.h_more") + "\n" + L.T("help.more") + (admin ? "\n" + L.T("help.admin") : ""));
            parts.Add($"<align=center><i><{Accent}>" + L.T("help.slogan") + "</color></i></align>");
            return Window(parts);
        }

        private static string Property(ulong me, Claim mine, Role myRole)
        {
            var own = new List<string> { Heading("help.h_property") };
            if (mine == null) own.Add(L.T("help.yours_none", ("anchor", A)));
            else
            {
                own.Add(L.T("help.yours", ("claim", mine.DisplayName), ("w", $"{mine.Width:0}"), ("d", $"{mine.Depth:0}"),
                    ("role", L.RoleShort(mine, myRole))));
                string builders = Names(mine.Builders.FindAll(id => id != me), MostNames);
                if (builders != null) own.Add(L.T("help.builders", ("builders", builders)));
                string guests = Names(mine.GuestIds(), MostNames);
                if (mine.IsServerOwned) own.Add(L.T("server.rules"));
                else if (guests != null) own.Add(L.T("help.guests", ("guests", guests)));
            }
            string friends = Names(Plugin.Store.Friends.Of(me), MostNames);
            if (friends != null) own.Add(L.T("help.friends", ("friends", friends)));
            return string.Join("\n", own);
        }

        private const int MostNames = 8;

        public static string Names(IEnumerable<ulong> ids, int most = int.MaxValue)
        {
            var names = new List<string>();
            foreach (var id in ids) names.Add(World.NameOf(id));
            if (names.Count > most)
            {
                int more = names.Count - most;
                names.RemoveRange(most, more);
                names.Add("+" + more);
            }
            return names.Count > 0 ? string.Join(", ", names) : null;
        }

        private static string Map(SiteMap.Mark[,] map) =>
            SiteMap.Text(map) + "\n<align=center>" +
            L.T("help.map_legend", ("yours", $"<{SiteMap.Yours}>"), ("white", $"<{SiteMap.White}>"),
                ("friends", $"<{SiteMap.Friend}>"), ("others", $"<{SiteMap.Other}>"), ("end", "</color>")) +
            "\n" + Remark("help.map_scale", ("m", $"{SiteMap.Cell:0}")) + "</align>";

        private static string Window(List<string> parts)
        {
            var sections = new List<string>();
            foreach (var p in parts) sections.Add(p.Trim('\n').Replace('\n', WindowParts.VerticalTab));
            return "<size=90%><align=left>" + string.Join("\n", sections) + "</align></size>";
        }

        private const string Accent = "#FA2";
        private const string Danger = "#F54";
        private const string Command = "#7DF";
        private const string Good = "#8D6";
        private const string Muted = "#9AA";

        private static string Heading(string key) => $"<{Accent}><b>" + L.T(key) + "</b></color>";

        private static string Title(string text) => $"<align=center><size=115%><b><{Danger}>" + text + "</color></b></size></align>";

        private static string Remark(string key, params (string Name, object Value)[] args) => $"<i><{Muted}>" + L.T(key, args) + "</color></i>";

        private static readonly System.Text.RegularExpressions.Regex CommandPattern = new System.Text.RegularExpressions.Regex(
            @"/claim(?: (?:help|check|friend|guest|yes|remove|find|take|name|owner|delete|pin|info|list|status))?(?: (?:<[^<>]+>|\[[^\]]+\]|\d+|off|aus))*");

        public static string Style(string text) =>
            string.IsNullOrEmpty(text) ? text : CommandPattern.Replace(text, m => $"<{Command}>" + m.Value + "</color>");

        public static string Plain(string text) =>
            System.Text.RegularExpressions.Regex.Replace(
                (text ?? "").Replace(WindowParts.VerticalTab, '\n').Replace(WindowParts.LineSeparator, '\n'),
                "</?(b|i|align|size|indent|line-indent|line-height|mark|mspace|color)(=[^>]*)?>|<#[0-9A-Fa-f]{3,8}>", "");

        public static string Refused(string reason, string hint) => Join(
            L.T("refused", ("anchor", A), ("reason", reason)) + (hint != null ? "\n" + hint : ""),
            L.T("refused.tip", ("anchor", A)));

        public static string Ended(Claim c) => L.T("ended", ("claim", c.DisplayName), ("anchor", A));

        public static string Invitation(string from, int minutes) => Join(
            $"<b><{Accent}>" + L.T("invite.title", ("player", from)) + "</color></b>\n" +
            L.T("invite.answer", ("min", minutes)),
            L.T("invite.rights"),
            $"<b><{Danger}>" + L.T("invite.warning", ("player", from)) + "</color></b>",
            L.T("invite.end"));

        public static string Handover(string from, Claim c, int maxClaims, int minutes) => Join(
            $"<b><{Accent}>" + L.T("handover.title", ("player", from), ("claim", c.DisplayName)) + "</color></b>\n" +
            L.T("invite.answer", ("min", minutes)),
            c.IsServerOwned ? L.T("handover.text_server", ("max", maxClaims)) : L.T("handover.text", ("old", c.OwnerName), ("max", maxClaims)));

        private static string Join(params string[] paragraphs)
        {
            var list = new List<string>();
            foreach (var p in paragraphs)
                if (!string.IsNullOrEmpty(p)) list.Add(p.TrimEnd('\n'));
            return string.Join("\n\n", list);
        }
    }
}
