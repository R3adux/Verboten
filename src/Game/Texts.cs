using System;
using System.Collections.Generic;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Texts
    {
        private static string A => L.Anchor;
        private static int ExpiryDays => Math.Max(1, Plugin.Settings.ClaimExpiryDays.Value);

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
            yield return L.T("join.rules", ("seconds", Trespass.KickAfter));
            yield return L.T("join.commands");
            if (abandoned > 0) yield return L.T("join.abandoned", ("count", abandoned));
        }

        public static string Welcome(int abandoned) => Join(
            $"<b><{Good}>" + L.T("welcome.title") + "</color></b>",
            L.T("welcome.benefit", ("anchor", A)),
            $"<b><{Danger}>" + L.T("join.rules", ("seconds", Trespass.KickAfter)) + "</color></b>",
            L.T("welcome.commands"),
            abandoned > 0 ? L.T("join.abandoned", ("count", abandoned)) : null);

        public static string Border(Claim c, bool justKicked) => Join(
            justKicked ? L.T("border.kicked", ("claim", c.DisplayName)) : null,
            $"<b><{Danger}>" + L.T("border.title", ("claim", c.DisplayName)) + "</color></b>",
            L.T("border.rule", ("owner", c.OwnerName), ("seconds", Trespass.KickAfter)),
            L.T("border.flares", ("m", $"{ClaimGeometry.Zone:0}")));

        public static string FirstStart(List<Claim> claims, List<string> remarks)
        {
            bool any = claims.Count > 0;
            var title = new List<string> { $"<b><{(any ? Good : Accent)}>" + L.T(any ? "first.title" : "first.title_none") + "</color></b>" };
            foreach (var c in claims)
                title.Add(L.T("first.claim", ("w", $"{c.Width:0}"), ("d", $"{c.Depth:0}"), ("anchor", A), ("x", $"{c.AnchorX:0}"), ("z", $"{c.AnchorZ:0}")));
            var parts = new List<string> { string.Join("\n", title) };
            if (any) parts.Add(L.T("first.meaning"));
            parts.AddRange(remarks);
            parts.Add((any ? L.T("first.show") + "\n" + L.T("created.add") + "\n" : "") + L.T("more"));
            return Join(parts.ToArray());
        }

        public static string Expiry => L.T("expiry", ("days", ExpiryDays));

        public static string PinTipFor(ulong steamId)
        {
            var client = Notify.ClientOf(steamId);
            if (client == null || SenderContext.IsVerifiedConnection(client.connectionId, steamId) || Pins.HasPin(steamId) || Identity.IsAdminId(steamId)) return null;
            return L.T("pin.tip", ("max", Pin.MaxLength));
        }

        public static string Guide(string verdict) => Join(
            L.T("guide.title") + "\n" +
            L.T("guide.here", ("verdict", verdict)) + "\n" +
            L.T("guide.next", ("anchor", A)));

        public static string Created(Claim c, string note = null, string pinTip = null) => Join(
            $"<b><{Good}>" + L.T("created.title", ("claim", c.DisplayName)) + "</color></b>\n" +
            L.T("created.size", ("w", $"{c.Width:0}"), ("d", $"{c.Depth:0}")) + "\n" +
            L.T("created.add") + "\n" +
            L.T("more"),
            note,
            pinTip);

        public const int HelpPages = 3;

        public static string Help(ulong me, Claim mine, Role myRole, bool admin, int page, SiteMap.Mark[,] map = null)
        {
            page = Math.Max(1, Math.Min(HelpPages, page));
            var parts = new List<string> { Title(L.T("help.window_title")) };
            if (page == 1)
            {
                parts.Add(Property(me, mine, myRole));
                if (map != null)
                {
                    parts.Add(Map(map));
                }
            }
            else if (page == 2)
            {
                parts.Add(Heading("help.h_roles") + "\n" + L.T("help.roles"));
                parts.Add(Heading("help.h_size") + "\n" + L.T("help.size", ("anchor", A), ("max", L.MaxSize), ("count", ClaimActions.MaxClaims)));
                parts.Add(L.T("help.not_permitted", ("landing", $"{LandingDistance:0}"), ("gap", $"{ClaimGeometry.Gap:0}")) + "\n" +
                          L.T("help.moving", ("anchor", A)));
            }
            else
            {
                parts.Add(Heading("help.h_expiry") + "\n" + L.T("help.expiry", ("days", ExpiryDays)));
                var commands = new List<string>
                {
                    Heading("help.h_commands"), L.T("help.cmd_look"), L.T("help.cmd_people"), L.T("help.cmd_owning"), L.T("help.cmd_pin"),
                };
                if (admin) commands.Add(L.T("help.cmd_admin"));
                parts.Add(string.Join("\n", commands));
                parts.Add($"<align=center><i><{Accent}>" + L.T("help.slogan") + "</color></i></align>");
            }
            parts.Add($"<i><{Muted}>" + (page < HelpPages
                ? L.T("help.next", ("page", page), ("pages", HelpPages), ("next", page + 1))
                : L.T("help.first", ("page", page), ("pages", HelpPages))) + "</color></i>");
            return Window(parts);
        }

        private static string Property(ulong me, Claim mine, Role myRole)
        {
            var own = new List<string> { Heading("help.h_property") };
            if (mine == null) own.Add(L.T("help.yours_none"));
            else
            {
                own.Add(L.T("help.yours", ("claim", mine.DisplayName), ("w", $"{mine.Width:0}"), ("d", $"{mine.Depth:0}"),
                    ("role", L.RoleShort(mine, myRole))));
                if (mine.IsServerOwned) own.Add(L.T("server.rules"));
                else
                {
                    var guests = new List<string>();
                    foreach (var m in mine.Members) guests.Add(m.Name);
                    own.Add(L.T("help.guests", ("guests", guests.Count > 0 ? string.Join(", ", guests) : "–")));
                }
            }
            if (Identity.IsValidSteamId(me))
            {
                var friends = new List<string>();
                foreach (var f in Plugin.Store.Friends.Of(me)) friends.Add(World.NameOf(f));
                own.Add(L.T("help.friends", ("friends", friends.Count > 0 ? string.Join(", ", friends) : "–")));
            }
            return string.Join("\n", own);
        }

        private static string Map(SiteMap.Mark[,] map) =>
            SiteMap.Text(map) + "\n<align=center>" +
            L.T("help.map_legend", ("yours", $"<{SiteMap.Yours}>"), ("white", $"<{SiteMap.White}>"),
                ("friends", $"<{SiteMap.Friend}>"), ("others", $"<{SiteMap.Other}>"), ("end", "</color>")) +
            $"\n<i><{Muted}>" + L.T("help.map_scale", ("m", $"{SiteMap.Cell:0}")) + "</color></i></align>";

        private static string Window(List<string> parts)
        {
            var sections = new List<string>();
            foreach (var p in parts)
                if (!string.IsNullOrEmpty(p)) sections.Add(p.Trim('\n').Replace('\n', WindowParts.VerticalTab));
            return "<size=90%><align=left>" + string.Join("\n", sections) + "</align></size>";
        }

        private const string Accent = "#F5A623";
        private const string Danger = "#FF5A4F";
        private const string Command = "#7FD3FF";
        private const string Good = "#8FD16A";
        private const string Muted = "#9AA0A6";

        private static string Heading(string key) => $"<{Accent}><b>" + L.T(key) + "</b></color>";

        private static string Title(string text) => $"<align=center><size=115%><b><{Danger}>" + text + "</color></b></size></align>";

        private static readonly System.Text.RegularExpressions.Regex CommandPattern = new System.Text.RegularExpressions.Regex(
            @"/claim(?: (?:help|check|show|find|info|add|yes|remove|name|owner|delete|take|pin|list|status))?" +
            @"(?: (?:<[^<>]+>|\[[^\]]+\]|\d+(?:–\d+)?|gast|guest|off|aus))*");

        public static string Style(string text) =>
            string.IsNullOrEmpty(text) ? text : CommandPattern.Replace(text, m => $"<{Command}>" + m.Value + "</color>");

        public static string Plain(string text) =>
            System.Text.RegularExpressions.Regex.Replace(
                (text ?? "").Replace(WindowParts.VerticalTab, '\n').Replace(WindowParts.LineSeparator, '\n'),
                "</?(b|i|align|size|indent|line-indent|line-height|mark|mspace|color)(=[^>]*)?>|<#[0-9A-Fa-f]{3,8}>", "");

        public static string TakenOver(Claim c) => Join(
            $"<b><{Good}>" + L.T("takenover.title", ("claim", c.DisplayName)) + "</color></b>\n" +
            L.T("takenover.size", ("w", $"{c.Width:0}"), ("d", $"{c.Depth:0}")),
            L.T("takenover.add") + "\n" +
            L.T("takenover.grow"),
            Expiry,
            L.T("more"));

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

        public static string CheatsDisabled => L.T("cheats.disabled");

        private static string Join(params string[] paragraphs)
        {
            var list = new List<string>();
            foreach (var p in paragraphs)
                if (!string.IsNullOrEmpty(p)) list.Add(p.TrimEnd('\n'));
            return string.Join("\n\n", list);
        }
    }
}
