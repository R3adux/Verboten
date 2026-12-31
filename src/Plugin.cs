using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace Verboten
{
    [BepInPlugin(Guid, Name, Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "verboten.stationeers";
        public const string Name = "Verboten";
        public const string Version = "1.2.0";

        internal static ManualLogSource Log;
        internal static Settings Settings;
        internal static readonly Core.ClaimStore Store = new Core.ClaimStore();
        internal static readonly Core.KnownPlayerList Players = new Core.KnownPlayerList();

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            if (Harmony.HasAnyPatches(Guid))
            {
                Log.LogWarning($"{Name} is on this server twice. This copy ({Version}) stays off, remove one of them.");
                enabled = false;
                return;
            }
            Settings = new Settings(Config);
            Game.L.Load();

            try
            {
                _harmony = new Harmony(Guid);
                Register("sender check", Game.SenderContext.Register);
                Register("joining", Game.JoinWatch.Register);
                Register("persistence", Game.Persistence.Register);
                Register("commands", Game.CommandEntry.Register);
                Register("remote chat", Game.RemoteChat.Register);
                Register("protection", Game.Protection.Register);
                Register("claim anchor", Game.Anchor.Register);
                Register("explosion damage", Game.Damage.Register);
                Register("robots", Game.Robots.Register);
                Register("border flares", Game.Flares.Register);
                Register("microwave pylons", Game.Pylons.Register);
                Register("payloads", Game.Payloads.Register);
                Register("rockets", Game.Rockets.Register);
                Register("fire and gas", Game.Hazards.Register);
                Game.Hooks.InstallAll(_harmony);
                Log.LogInfo($"{Name} {Version} loaded.");
            }
            catch (Exception ex)
            {
                Log.LogError($"Failed to initialize: {ex}");
            }
        }

        private void Update()
        {
            try
            {
                Game.SenderContext.Tick();
                Game.JoinWatch.Tick();
                Game.Upkeep.Tick();
                Game.Notify.Tick();
                Game.Trespass.Tick();
                Game.Robots.Tick();
                Game.Flares.Tick();
                Game.Throws.Tick();
                Game.Payloads.Tick();
                Game.LostThings.Tick();
            }
            catch (Exception ex) { Log.LogError($"Update failed: {ex}"); }
        }

        private static void Register(string part, Action register)
        {
            try { register(); }
            catch (Exception ex) { Log.LogError($"Failed to register {part}: {ex}"); }
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
        }
    }
}
