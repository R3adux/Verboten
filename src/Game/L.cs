using System;
using System.Collections.Generic;
using System.IO;
using Verboten.Core;

namespace Verboten.Game
{
    public static class L
    {
        private static readonly Dictionary<Language, Dictionary<string, string>> Tables = new Dictionary<Language, Dictionary<string, string>>();

        public static void Load()
        {
            foreach (Language lang in Enum.GetValues(typeof(Language)))
            {
                string resource = $"Verboten.Lang.{Code(lang)}.txt";
                try
                {
                    using (var stream = typeof(L).Assembly.GetManifestResourceStream(resource))
                    {
                        if (stream == null) { Plugin.Log.LogError($"Texts '{resource}' are missing."); continue; }
                        using (var reader = new StreamReader(stream))
                            Tables[lang] = LangTable.Parse(reader.ReadToEnd());
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"Could not read the texts '{resource}': {ex.Message}");
                }
            }
            Claim.DefaultName = owner => T("claim.default_name", ("owner", owner));
            Claim.ServerName = () => T("server.owner");
            Claim.ServerDefaultName = () => T("server.default_name");
            Claim.IsServerAdmin = Identity.IsServerAdmin;
        }

        public static string Code(Language lang) => lang == Language.Deutsch ? "de" : "en";

        private static Language Current => Plugin.Settings?.Language.Value ?? Language.English;

        public static string Denied(string what, Claim claim) =>
            T("denied." + what, ("claim", claim.DisplayName), ("status", T(claim.IsServerOwned ? "status.server" : "status.private")));

        public static string T(string key, params (string Name, object Value)[] args)
        {
            string template = null;
            if (Tables.TryGetValue(Current, out var table)) table.TryGetValue(key, out template);
            if (template == null && Tables.TryGetValue(Language.English, out var english)) english.TryGetValue(key, out template);
            return LangTable.Format(template ?? key, args);
        }

        public static string Anchor => T("anchor.autolathe");

        public static string MaxSize => T("size.max", ("max", $"{ClaimGeometry.MaxSpan:0} x {ClaimGeometry.MaxSpan:0}"));

        public static string Direction(float dx, float dz)
        {
            string name = ClaimGeometry.Compass(dx, dz);
            return name.Length == 0 ? "" : T("dir." + name);
        }

        public static string Role(Role role) => T("role." + role.ToString().ToLowerInvariant());

        public static string RoleOn(Claim claim, Role role) =>
            claim != null && claim.IsServerOwned && role == Core.Role.Owner ? T("role.admin") : Role(role);

        public static string RoleShort(Claim claim, Role role) =>
            T(claim != null && claim.IsServerOwned && role == Core.Role.Owner ? "role_short.admin" : "role_short." + role.ToString().ToLowerInvariant());

        public static string Problem(ClaimGeometry.Problem p) =>
            T(p.Key, ("m", p.Meters), ("claim", p.Other), ("gap", $"{ClaimGeometry.Gap:0}"));

        public static string MoveHint(ClaimGeometry.Problem p)
        {
            string dir = Direction(p.MoveX, p.MoveZ);
            if (dir.Length == 0) return null;
            float m = (float)Math.Ceiling(Math.Sqrt(p.MoveX * p.MoveX + p.MoveZ * p.MoveZ));
            return T("hint.move", ("m", $"{m:0}"), ("dir", dir));
        }
    }
}
