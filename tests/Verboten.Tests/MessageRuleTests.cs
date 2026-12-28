using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Verboten.Core;
using Xunit;
using Xunit.Abstractions;

namespace Verboten.Tests
{
    public class MessageRuleTests
    {
        private readonly ITestOutputHelper _out;
        public MessageRuleTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Unknown_NeedsBuild()
        {
            var r = MessageRules.For("SomeMessageFromAFutureUpdate");
            Assert.Equal(MessageRules.Check.Permission, r.Check);
            Assert.Equal(Permission.Build, r.Needs);
            Assert.False(r.IgnorePositions);
        }

        [Theory]
        [InlineData("InteractionMessage", Permission.Use)]
        [InlineData("MoveToSlotMessage", Permission.Containers)]
        [InlineData("SwapSlotsMessage", Permission.Containers)]
        [InlineData("MineAsteroidMessage", Permission.Mining)]
        [InlineData("AttackWithMessage", Permission.Build)]
        [InlineData("CreateStructureMessage", Permission.Build)]
        [InlineData("ConstructionCreationMessage", Permission.Build)]
        [InlineData("DestroyThingRequest", Permission.Build)]
        public void KnownActions(string type, Permission needs)
        {
            var r = MessageRules.For(type);
            Assert.Equal(MessageRules.Check.Permission, r.Check);
            Assert.Equal(needs, r.Needs);
        }

        [Fact]
        public void FlareGun_ChecksTheFlightPath()
        {
            var r = MessageRules.For("FireProjectileMessage");
            Assert.Equal(MessageRules.Check.Permission, r.Check);
            Assert.Equal(Permission.Containers, r.Needs);
            Assert.True(r.Flight && r.ActorZone && r.IgnorePositions);
            Assert.True(MessageRules.MaxShotSpeed > 256f);
        }

        [Fact]
        public void Mining_HasBuffer_DroppingIgnoresPosition()
        {
            Assert.True(MessageRules.For("MineAsteroidMessage").Buffer > 0);
            Assert.True(MessageRules.For("MoveToWorldMessage").IgnorePositions);
        }

        [Theory]
        [InlineData("ChatMessage")]
        [InlineData("VerifyPlayer")]
        [InlineData("PingObjectMessage")]
        public void Harmless_AreSkipped(string type) => Assert.Equal(MessageRules.Check.Skip, MessageRules.For(type).Check);

        [Theory]
        [InlineData("EntityStateMessage")]
        [InlineData("RespawnMessage")]
        [InlineData("RelinquishControlMessage")]
        [InlineData("HumanIdentityMessage")]
        [InlineData("AnimationEmoteMessage")]
        [InlineData("ChatStatusMessage")]
        public void AboutOthers_IsNotAllowed(string type) => Assert.True(MessageRules.For(type).SelfOnly);

        [Theory]
        [InlineData("HumanIdentityMessage", true)]
        [InlineData("AnimationEmoteMessage", true)]
        [InlineData("ChatStatusMessage", true)]
        [InlineData("EntityStateMessage", false)]
        [InlineData("RespawnMessage", false)]
        [InlineData("RelinquishControlMessage", false)]
        public void NewBody_CountsOnlyForHarmlessMessages(string type, bool counts) =>
            Assert.Equal(counts, MessageRules.For(type).NewBodyCounts);

        [Fact]
        public void ServerOnlyClock_FromAClient_IsACheat() =>
            Assert.Equal(MessageRules.Cheat.Never, MessageRules.For("SyncTimeMessage").Cheat);

        [Fact]
        public void Guests_OpenDoors_ButUseNothingElse()
        {
            var guest = Roles.Of(Role.Guest);
            Assert.Equal(Permission.Doors, MessageRules.DoorUse.Needs);
            Assert.Equal(MessageRules.DoorUse.Needs, guest & MessageRules.DoorUse.Needs);
            Assert.Equal(Permission.None, guest & MessageRules.For("InteractionMessage").Needs);
            Assert.Equal(Permission.None, guest & MessageRules.For("RequestInteractionToServer").Needs);
            Assert.NotEqual(MessageRules.For("MoveToSlotMessage").Needs, guest & MessageRules.For("MoveToSlotMessage").Needs);
            Assert.NotEqual(Permission.Build, guest & Permission.Build);
            foreach (var role in new[] { Role.Friend, Role.Owner })
            {
                Assert.Equal(Permission.Doors, Roles.Of(role) & Permission.Doors);
                Assert.Equal(Permission.Use, Roles.Of(role) & Permission.Use);
            }
            Assert.Equal(Permission.None, Roles.Of(Role.None) & Permission.Doors);
            Assert.Equal(Permission.Doors, Permission.All & Permission.Doors);
        }

        [Fact]
        public void GettingUp_IsFreeForEveryone()
        {
            Assert.Equal(Permission.None, MessageRules.OwnSeat.Needs);
            Assert.Equal(MessageRules.Check.Permission, MessageRules.OwnSeat.Check);
            var index = new ClaimIndex(new[] { Make.Claim(0, 0) }, 1);
            Assert.Null(index.FirstBlockingNear(0, 0, 0, Make.Stranger, MessageRules.OwnSeat.Needs));
        }

        [Theory]
        [InlineData(true,     0,   1,   true)]
        [InlineData(true,     0,   2,   true)]
        [InlineData(true,     1,   0,   false)]
        [InlineData(true,     1,   1,   false)]
        [InlineData(true,     0,   0,   false)]
        [InlineData(false,    0,   1,   false)]
        public void SwitchesOn(bool dangerous, int now, int state, bool result) =>
            Assert.Equal(result, MessageRules.SwitchesOn(dangerous, now, state));

        [Theory]
        [InlineData(false, true,  true,  false, false, false)]
        [InlineData(false, false, true,  false, false, false)]
        [InlineData(true,  true,  false, false, false, true)]
        [InlineData(true,  false, true,  false, false, true)]
        [InlineData(true,  false, false, false, false, true)]
        [InlineData(true,  true,  true,  false, false, false)]
        [InlineData(true,  true,  false, true,  false, false)]
        [InlineData(true,  false, false, true,  false, false)]
        [InlineData(false, true,  true,  false, true,  true)]
        [InlineData(false, false, true,  false, true,  true)]
        public void Click_MovesItems(bool onSlot, bool handEmpty, bool slotEmpty, bool ownBody, bool onItem, bool moves) =>
            Assert.Equal(moves, MessageRules.ClickMovesItems(onSlot, handEmpty, slotEmpty, ownBody, onItem));

        [Theory]
        [InlineData(1,  int.MaxValue, null,         false)]
        [InlineData(25, null,         int.MaxValue, false)]
        [InlineData(5,  5,            null,         false)]
        [InlineData(5,  null,         5,            false)]
        [InlineData(1,  null,         null,         true)]
        [InlineData(5,  4,            int.MaxValue, true)]
        [InlineData(5,  null,         4,            true)]
        public void SplitFalls(int amount, int? hand, int? otherHand, bool falls) =>
            Assert.Equal(falls, MessageRules.SplitFalls(amount, hand, otherHand));

        [Fact]
        public void UsingAndHazards_AreLikeDropping_WithoutTheOwnBodyExemption()
        {
            foreach (var rule in new[] { MessageRules.LikeDropping, MessageRules.Hazard })
            {
                Assert.Equal(Permission.Containers, rule.Needs);
                Assert.True(rule.ActorZone);
                Assert.True(rule.IgnorePositions);
                Assert.False(rule.OwnBodyFree);
                Assert.NotEqual(rule.Needs, Roles.Of(Role.Guest) & rule.Needs);
                Assert.Equal(rule.Needs, Roles.Of(Role.Friend) & rule.Needs);
            }
            Assert.Null(MessageRules.LikeDropping.Denied);
            Assert.Equal("hazard", MessageRules.Hazard.Denied);
            Assert.True(MessageRules.For("MoveToWorldMessage").OwnBodyFree);
            Assert.Null(MessageRules.For("MoveToWorldMessage").Denied);
        }

        [Fact]
        public void Welding_AlsoCountsWhereTheWelderStands()
        {
            var weld = MessageRules.Weld;
            var tools = MessageRules.For("AttackWithMessage");
            Assert.Equal(tools.Needs, weld.Needs);
            Assert.Equal(tools.ProtectPeople, weld.ProtectPeople);
            Assert.False(tools.ActorZone);
            Assert.True(weld.ActorZone);
            Assert.False(weld.OwnBodyFree);
            Assert.False(weld.IgnorePositions);
            Assert.Equal("hazard", weld.Denied);
        }

        [Theory]
        [InlineData(true,  true,  false, true,  true)]
        [InlineData(true,  true,  true,  false, false)]
        [InlineData(true,  true,  true,  true,  false)]
        [InlineData(true,  false, false, true,  false)]
        [InlineData(false, true,  false, true,  false)]
        public void OpensGas(bool gas, bool valve, bool openNow, bool opens, bool result) =>
            Assert.Equal(result, MessageRules.OpensGas(gas, valve, openNow, opens));

        [Fact]
        public void ContainerClick_GuestsMayNot_FriendsMay()
        {
            var needs = MessageRules.ContainerClick.Needs;
            Assert.Equal(Permission.Containers, needs);
            Assert.NotEqual(needs, Roles.Of(Role.Guest) & needs);
            Assert.Equal(needs, Roles.Of(Role.Friend) & needs);
            Assert.Equal(needs, Roles.Of(Role.Owner) & needs);
            Assert.Equal(MessageRules.Check.Permission, MessageRules.ContainerClick.Check);
        }

        [SkippableFact]
        public void RealGame_RuleNamesExist()
        {
            var managed = GameApiTestsPaths.Managed;
            Skip.IfNot(File.Exists(Path.Combine(managed, "Assembly-CSharp.dll")), "Game not found");
            using var context = new MetadataLoadContext(new PathAssemblyResolver(Directory.GetFiles(managed, "*.dll")), "mscorlib");
            var asm = context.LoadFromAssemblyPath(Path.Combine(managed, "Assembly-CSharp.dll"));
            var processable = asm.GetType("Assets.Scripts.Networking.IMessageProcessable");

            var messageTypes = new HashSet<string>();
            foreach (var t in SafeTypes(asm))
                if (!t.IsAbstract && !t.IsInterface && processable.IsAssignableFrom(t)) messageTypes.Add(t.Name);

            var missing = MessageRules.ListedNames.Where(n => !messageTypes.Contains(n)).ToList();
            Assert.True(missing.Count == 0, "Rule names not found in the game: " + string.Join(", ", missing));

            var unlisted = messageTypes.Where(n => !MessageRules.ListedNames.Contains(n)).OrderBy(n => n).ToList();
            _out.WriteLine($"{messageTypes.Count} message types, {unlisted.Count} use the default (Build): {string.Join(", ", unlisted)}");
        }

        private static IEnumerable<Type> SafeTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
        }
    }
}
