using System;
using System.Collections.Generic;

namespace Verboten.Core
{
    public static class MessageRules
    {
        public enum Check
        {
            Skip,
            Permission,
        }

        public enum Cheat
        {
            None,
            Never,
            VanillaCheat,
        }

        public sealed class Rule
        {
            public Check Check = Check.Permission;
            public Permission Needs = Permission.Build;
            public float Buffer;
            public bool IgnorePositions;
            public bool ActorZone;
            public bool ProtectPeople;
            public Cheat Cheat;
            public bool SelfOnly;
            public bool NewBodyCounts;
            public bool Flight;
            public bool OwnBodyFree = true;
            public string Denied;

            public float PositionBuffer => (Needs & Permission.Build) != 0 ? Math.Max(Buffer, ClaimGeometry.Zone) : Buffer;
        }

        public const float MiningBuffer = 2f;

        public const float FlightSeconds = 1.5f;
        public const float MaxShotSpeed = 300f;
        public const float MaxShotOffset = 30f;

        public static readonly string[] ServerOnly = { "CreateThing", "Interact", "UpdatePauseMessage", "GameMetaData" };

        public static readonly Rule ContainerClick = new Rule { Needs = Permission.Containers };

        public static readonly Rule DoorUse = new Rule { Needs = Permission.Doors, Denied = "door" };

        public static readonly Rule OwnSeat = new Rule { Needs = Permission.None };

        public static bool ClickMovesItems(bool onSlot, bool handEmpty, bool slotEmpty, bool slotHoldsOwnBody, bool onItem)
        {
            if (onSlot) return !slotHoldsOwnBody && !(handEmpty && slotEmpty);
            return onItem;
        }

        public static bool SplitFalls(int amount, int? hand, int? otherHand) => amount > (hand ?? otherHand ?? 0);

        public static readonly Rule LikeDropping = new Rule
        {
            Needs = Permission.Containers, IgnorePositions = true, ActorZone = true, OwnBodyFree = false,
        };

        public static readonly Rule Hazard = new Rule
        {
            Needs = Permission.Containers, IgnorePositions = true, ActorZone = true, OwnBodyFree = false, Denied = "hazard",
        };

        public static bool OpensGas(bool gasContainer, bool valve, bool openNow, bool opens) => gasContainer && valve && !openNow && opens;

        public static bool SwitchesOn(bool dangerousSwitch, int stateNow, int stateNew) => dangerousSwitch && stateNow == 0 && stateNew != 0;

        public static readonly Rule Weld = new Rule
        {
            Needs = Permission.Build, ProtectPeople = true, ActorZone = true, OwnBodyFree = false, Denied = "hazard",
        };

        private static readonly Rule Skip = new Rule { Check = Check.Skip };
        private static readonly Rule Default = new Rule { Needs = Permission.Build };

        private static readonly Dictionary<string, Rule> Rules = Build();

        public static Rule For(string typeName) =>
            typeName != null && Rules.TryGetValue(typeName, out var rule) ? rule : Default;

        public static IEnumerable<string> ListedNames => Rules.Keys;

        private static Dictionary<string, Rule> Build()
        {
            var r = new Dictionary<string, Rule>();
            void Set(Rule rule, params string[] names) { foreach (var n in names) r[n] = rule; }

            Set(Skip,
                "Handshake", "VerifyPlayer", "VerifyPlayerRequest",
                "ChatMessage", "DismissHelperHintMessage",
                "PingBoxMessage", "PingObjectMessage", "PingPositionMessage", "PlayAudioClipsDataMessage",
                "PlayWorldAudioClipsDataMessage", "AvailableDLCMessage",
                "JetpackStateMessage", "EmitSparksMessage", "WeldingEffect", "HumanSpawnEffect",
                "ServerRunCommandMessage");

            Set(new Rule { SelfOnly = true },
                "EntityStateMessage", "RespawnMessage", "RelinquishControlMessage");
            Set(new Rule { SelfOnly = true, NewBodyCounts = true },
                "HumanIdentityMessage", "AnimationEmoteMessage", "BlendShapeEmoteMessage", "BlendShapeEmoteResetMessage",
                "BlendShapeNuancedMessage", "ChatStatusMessage");

            Set(new Rule { Needs = Permission.Use },
                "InteractionMessage", "RequestInteractionToServer", "RequestUseItemToServer");

            Set(new Rule { Needs = Permission.Containers },
                "MoveToSlotMessage", "SwapSlotsMessage", "MergeStackablesMessage", "UseStackableMessage",
                "SortContentsMessage", "FabricatorJobMessage", "FabricatorJobDeleteMessage", "SetRecipeMessage",
                "AddPrintingComponenetMessage");
            Set(new Rule { Needs = Permission.Containers, IgnorePositions = true, ActorZone = true },
                "MoveToWorldMessage", "MoveToWorldPositionMessage");
            Set(new Rule { Needs = Permission.Containers, IgnorePositions = true, ActorZone = true, Flight = true, Buffer = 2f },
                "FireProjectileMessage");

            Set(new Rule { Needs = Permission.Build, ProtectPeople = true }, "AttackWithMessage");

            Set(new Rule { Cheat = Cheat.Never }, "SyncGameMode", "SyncCustomGrowSpeed", "ThingSpawnMessage", "SyncTimeMessage");

            Set(new Rule { Cheat = Cheat.VanillaCheat }, "AddGasCommand", "SpawnDynamicThingMaxStackMessage", "SpawnSpawnDataMessage");

            Set(new Rule { Needs = Permission.Mining, Buffer = MiningBuffer },
                "MineAsteroidMessage", "AsteroidVoxelMessage", "AsteroidVoxelPaintMessage");

            return r;
        }
    }
}
