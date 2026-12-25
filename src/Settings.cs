using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;

namespace Verboten
{
    public enum Language
    {
        English,
        Deutsch,
    }

    public sealed class Settings
    {
        public readonly ConfigEntry<Language> Language;
        public readonly ConfigEntry<int> ClaimsPerPlayer;
        public readonly ConfigEntry<int> ClaimExpiryDays;
        public readonly ConfigEntry<int> KickAfterSeconds;
        public readonly ConfigEntry<bool> BuildingInLandingZone;
        public readonly ConfigEntry<string> AdminSteamIds;

        public Settings(ConfigFile config)
        {
            Language = config.Bind("General", "Language", Verboten.Language.English,
                "Language of everything players read (chat lines, windows): English or Deutsch. The log stays English.");
            ClaimsPerPlayer = config.Bind("Claims", "ClaimsPerPlayer", 3,
                "How many claims a player can own. A claim covers the base around its autolathe and grows with it, up to 50 x 50 m. " +
                "For a bigger base, players build another autolathe at the edge: their own claims may touch.");
            ClaimExpiryDays = config.Bind("Claims", "ClaimExpiryDays", 7,
                "Days (counted only while the server runs) without the owner or a friend online before a claim is abandoned.");
            KickAfterSeconds = config.Bind("Claims", "KickAfterSeconds", 15,
                "Seconds a stranger may stay in someone else's claim before they are disconnected (2 to 60). " +
                "Whoever had a claim come to them (created or grown around them, or their rights removed while inside) gets at least 10.");
            BuildingInLandingZone = config.Bind("Claims", "BuildingInLandingZone", true,
                "true: everyone may build at the landing zone (spawn radius + 20 m). " +
                "false: only admins can build or take things apart there. " +
                "Either way claims stay outside spawn radius + 10 m.");
            AdminSteamIds = config.Bind("Admins", "AdminSteamIds", "",
                "Comma-separated SteamID64 list of admins (the host is always an admin). " +
                "Whoever joins over an IP address also needs a PIN, and it has to come first: " +
                "/claim pin <code> in the game, then the SteamID here, then restart the server. Better take a long one.");
            DropOldEntries(config);
        }

        private static void DropOldEntries(ConfigFile config)
        {
            try
            {
                if (!(AccessTools.Property(typeof(ConfigFile), "OrphanedEntries")?.GetValue(config, null) is IDictionary old) || old.Count == 0)
                    return;
                var names = new List<string>();
                foreach (var key in old.Keys) names.Add(key.ToString());
                old.Clear();
                config.Save();
                Plugin.Log?.LogInfo($"Removed settings that no longer exist from the config file: {string.Join(", ", names)}");
            }
            catch
            {
            }
        }
    }
}
