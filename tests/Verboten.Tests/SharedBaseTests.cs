using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class SharedBaseTests
    {
        private const ulong Olaf = Make.Owner, Bea = Make.Friend, Gus = Make.Guest, Stan = Make.Stranger;

        private static IEnumerable<(float, float, ulong)> Row(ulong owner, float fromX, int count, float step = 2f, float z = 0f) =>
            Enumerable.Range(0, count).Select(i => (fromX + i * step, z, owner));

        private static SharedBase At(params IEnumerable<(float, float, ulong)>[] parts) => SharedBase.Around(0f, 0f, parts.SelectMany(p => p));

        [Fact]
        public void EverythingWithinTheStartSquare_BelongsToIt_ConnectedOrNot()
        {
            var b = At(new[] { (5f, 5f, Bea), (-5f, -5f, Olaf), (5.5f, -5f, Gus) });
            Assert.Equal((1, 1, 0), (b.PartsOf(Olaf), b.PartsOf(Bea), b.PartsOf(Gus)));
            Assert.True(b.Contains(5f, 5f));
            Assert.False(b.Contains(5.5f, -5f));
        }

        [Fact]
        public void PartsUpTo5mApart_FormOneBuilding()
        {
            var b = At(Row(Olaf, 0f, 3), Row(Bea, 9f, 4, 5f), Row(Stan, 29.5f, 3));
            Assert.Equal((3, 4, 0), (b.PartsOf(Olaf), b.PartsOf(Bea), b.PartsOf(Stan)));
            Assert.Equal(new[] { Olaf, Bea }, b.Builders.OrderBy(id => id));
        }

        [Fact]
        public void AcrossACorner_BothDistancesCount()
        {
            var b = At(new[] { (4f, 4f, Olaf), (9f, 9f, Bea), (14f, 14.5f, Gus) });
            Assert.Equal((1, 1, 0), (b.PartsOf(Olaf), b.PartsOf(Bea), b.PartsOf(Gus)));
        }

        [Fact]
        public void PartsOnTheSameSpot_AllCount()
        {
            var b = At(new[] { (8f, 0f, Bea), (8f, 0f, Bea), (4f, 0f, Olaf), (8f, 0f, Gus) });
            Assert.Equal((1, 2, 1), (b.PartsOf(Olaf), b.PartsOf(Bea), b.PartsOf(Gus)));
        }

        [Fact]
        public void EndsAsFarOutAsAClaimReaches()
        {
            var b = At(Row(Bea, 0f, 40));
            Assert.Equal(23, b.PartsOf(Bea));
            Assert.True(b.Contains(44f, 0f));
            Assert.False(b.Contains(46f, 0f));
        }

        [Fact]
        public void NothingAround_NobodyBuilt()
        {
            var b = At(Row(Bea, 6f, 9));
            Assert.Empty(b.Builders);
            Assert.Empty(b.BuildersBesides(Olaf, _ => true));
        }

        [Fact]
        public void CoBuilders_From5Parts_TheBusiestFirst_OnlyWhoCounts()
        {
            var b = At(Row(Olaf, 0f, 2, 1f), Row(Gus, 0f, 5, 1f), Row(Bea, 0f, 9, 1f), Row(Stan, 0f, 4, 1f));
            Assert.Equal(new[] { Bea, Gus }, b.BuildersBesides(Olaf, _ => true));
            Assert.Equal(new[] { Gus }, b.BuildersBesides(Olaf, id => id != Bea));
            Assert.Equal(new[] { Gus }, b.BuildersBesides(Bea, _ => true));
        }

        [Fact]
        public void EquallyBusy_StaysInTheSameOrder()
        {
            Assert.Equal(new[] { Bea, Gus }, At(Row(Gus, 0f, 5, 1f), Row(Bea, 0f, 5, 1f)).BuildersBesides(Olaf, _ => true));
            Assert.Equal(new[] { Bea, Gus }, At(Row(Bea, 0f, 5, 1f), Row(Gus, 0f, 5, 1f)).BuildersBesides(Olaf, _ => true));
        }

        [Theory]
        [InlineData(1, 3, false)]
        [InlineData(1, 4, true)]
        [InlineData(33, 100, true)]
        [InlineData(34, 100, false)]
        [InlineData(0, 0, false)]
        public void Small_IsLessThanAThirdOfTheBusiest(int parts, int largest, bool small) => Assert.Equal(small, SharedBase.IsSmall(parts, largest));
    }

    public class BuilderTests
    {
        private const ulong Olaf = Make.Owner, Fred = Make.Friend, Gina = Make.Guest, Bea = Make.Stranger, Nobody = 76561198000000009UL;

        private static Claim Shared()
        {
            var c = Make.WithMembers();
            c.Builders.Add(Bea);
            return c;
        }

        [Fact]
        public void MayDoEverythingButManage_OnlyOnThatClaim()
        {
            var c = Shared();
            Assert.Equal(Role.Builder, c.RoleOf(Bea));
            Assert.Equal(Permission.All & ~Permission.Manage, c.PermissionsOf(Bea));
            var another = Make.WithMembers(100f);
            Assert.Equal(Role.None, another.RoleOf(Bea));
            Assert.Equal(Permission.None, another.PermissionsOf(Bea));
        }

        [Fact]
        public void TheStrongerRoleCounts()
        {
            var c = Shared();
            c.Builders.Add(Olaf);
            c.Builders.Add(Fred);
            c.Builders.Add(Gina);
            Assert.Equal(Role.Owner, c.RoleOf(Olaf));
            Assert.Equal(Role.Friend, c.RoleOf(Fred));
            Assert.Equal(Role.Builder, c.RoleOf(Gina));
        }

        [Fact]
        public void Ours_OwnerFriendsAndCoBuilders()
        {
            var c = Shared();
            Assert.True(c.IsOurs(Olaf) && c.IsOurs(Fred) && c.IsOurs(Bea));
            Assert.False(c.IsOurs(Gina));
            Assert.False(c.IsOurs(Nobody));
        }

        [Fact]
        public void ServerClaims_KnowNoCoBuilders()
        {
            var c = Shared();
            c.OwnerId = Claim.ServerOwner;
            Assert.Equal(Role.Guest, c.RoleOf(Bea));
            Assert.False(c.IsOurs(Bea));
        }

        [Fact]
        public void KeepTheClaimAlive_LikeFriends()
        {
            var c = Shared();
            Assert.True(c.HasGuardianOnline(id => id == Bea));
            Assert.False(c.HasGuardianOnline(id => id == Gina));
        }

        [Fact]
        public void Derelict_ProtectsNothing_ForThemEither()
        {
            var c = Shared();
            c.State = ClaimState.Abandoned;
            Assert.Equal(Permission.All, c.PermissionsOf(Nobody));
            Assert.Equal(Permission.All, c.PermissionsOf(Bea));
        }

        [Fact]
        public void Clone_HasItsOwnList()
        {
            var c = Shared();
            var clone = c.Clone();
            clone.Builders.Add(Nobody);
            Assert.Equal(new[] { Bea }, c.Builders);
            Assert.Equal(new[] { Bea, Nobody }, clone.Builders);
        }

        [Fact]
        public void TheirOwnClaims_KeepTheGap()
        {
            var c = Shared();
            var theirs = Make.Claim(50f, 0f, 15f, Bea, "Bea");
            Assert.False(ClaimGeometry.MayTouch(c, theirs));
            Assert.Equal(ClaimGeometry.Gap, ClaimGeometry.GapBetween(theirs, c));
        }

        [Fact]
        public void Load_Repairs()
        {
            var store = new ClaimStore();
            var c = Make.Claim(0f, 0f);
            c.Builders = null;
            var d = Make.Claim(100f, 0f);
            d.Builders.AddRange(new[] { 0UL, Olaf, Bea });
            store.Load(new[] { c, d });
            Assert.Empty(store.Index.Claims[0].Builders);
            Assert.Equal(new[] { Bea }, store.Index.Claims[1].Builders);
        }

        [Fact]
        public void EndOfAFriendship_LeavesTheBaseTheyBuiltTogether()
        {
            var store = new ClaimStore();
            var c = Make.Claim(0f, 0f);
            c.Builders.Add(Fred);
            store.Load(new[] { c, Make.Claim(100f, 0f) }, new[] { new Friendship { A = Olaf, B = Fred } });
            Assert.Equal(Role.Friend, store.Index.Claims[0].RoleOf(Fred));
            store.SetFriends(Olaf, Fred, false);
            Assert.Equal(Role.Builder, store.Index.Claims[0].RoleOf(Fred));
            Assert.Equal(Role.None, store.Index.Claims[1].RoleOf(Fred));
        }

        [Fact]
        public void File_KeepsCoBuilders_AndWaitingAutolathes()
        {
            using var ms = new MemoryStream();
            ClaimFile.Write(ms, new ClaimFile
            {
                SharedKnown = true,
                Claims = new List<Claim> { Shared() },
                Waiting = new List<WaitingAnchor> { new WaitingAnchor { AnchorId = 4711, Player = Bea } },
            });
            ms.Position = 0;
            var file = ClaimFile.Read(ms);
            Assert.True(file.SharedKnown);
            Assert.Equal(new[] { Bea }, file.Claims[0].Builders);
            Assert.Equal((4711L, Bea), (file.Waiting.Single().AnchorId, file.Waiting.Single().Player));
        }

        [Fact]
        public void File_FromBefore_HasNeither()
        {
            using var ms = new MemoryStream();
            ClaimFile.Write(ms, new ClaimFile { BuildersKnown = true, Claims = new List<Claim> { Make.Claim(0f, 0f) } });
            string text = Encoding.UTF8.GetString(ms.ToArray()).Replace(" SharedKnown=\"false\"", "");
            Assert.DoesNotContain("SharedKnown", text);
            Assert.DoesNotContain("<Builder>", text);
            Assert.DoesNotContain("<Waiting", text);
            var file = ClaimFile.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)));
            Assert.True(file.BuildersKnown);
            Assert.False(file.SharedKnown);
            Assert.Empty(file.Waiting);
            Assert.Empty(file.Claims[0].Builders);
        }
    }

    public class CutOutTests
    {
        private static Claim Base(float reach = 20f) => Make.Claim(0f, 0f, reach);

        private static List<(float X, float Z)> Block(float minX, float maxX, float minZ, float maxZ, float step = 2f)
        {
            var list = new List<(float, float)>();
            for (float x = minX; x <= maxX; x += step)
                for (float z = minZ; z <= maxZ; z += step) list.Add((x, z));
            return list;
        }

        [Fact]
        public void PullsBackFromTheirWing_KeepsTheRest()
        {
            var c = Base();
            var cut = ClaimGeometry.CutOut(c, Block(12f, 18f, -8f, 8f), Block(-18f, 8f, -8f, 8f), SharedBase.MinParts);
            Assert.NotNull(cut);
            Assert.Equal((-20f, 11.99f, -20f, 20f), (cut.MinX, cut.MaxX, cut.MinZ, cut.MaxZ));
            Assert.Equal((-20f, 20f, -20f, 20f), (c.MinX, c.MaxX, c.MinZ, c.MaxZ));
        }

        [Fact]
        public void TwoWings_BothSidesPullBack()
        {
            var theirs = Block(12f, 18f, -4f, 4f);
            theirs.AddRange(Block(-4f, 4f, -18f, -12f));
            var cut = ClaimGeometry.CutOut(Base(), theirs, Block(-10f, 10f, -10f, 10f), SharedBase.MinParts);
            Assert.NotNull(cut);
            Assert.True(cut.Contains(10f, -10f));
            Assert.All(theirs, p => Assert.False(cut.Contains(p.X, p.Z)));
        }

        [Fact]
        public void AFewOfOurPartsMayBeLost_FiveMayNot()
        {
            var theirs = Block(12f, 18f, -8f, 8f);
            var ours = Block(-8f, 8f, -8f, 8f);
            ours.AddRange(new[] { (14f, 9f), (14f, 11f), (16f, 9f), (16f, 11f) });
            Assert.NotNull(ClaimGeometry.CutOut(Base(), theirs, ours, SharedBase.MinParts));
            for (float z = -18f; z <= 18f; z += 2f)
                ours.AddRange(new[] { (18f, z), (-18f, z), (z, 18f), (z, -18f) });
            Assert.Null(ClaimGeometry.CutOut(Base(), theirs, ours, SharedBase.MinParts));
        }

        [Fact]
        public void NextToTheAutolathe_OrAllMixedUp_ItStays()
        {
            Assert.Null(ClaimGeometry.CutOut(Base(), new List<(float X, float Z)> { (2f, 2f) }, Block(-8f, 8f, -8f, 8f), SharedBase.MinParts));
            Assert.Null(ClaimGeometry.CutOut(Base(), Block(-9f, 9f, -9f, 9f), Block(-10f, 10f, -10f, 10f), SharedBase.MinParts));
        }

        [Fact]
        public void NeverCloserThan5mToTheAutolathe()
        {
            var theirs = Block(6f, 18f, -8f, 8f);
            var cut = ClaimGeometry.CutOut(Base(), theirs, Block(-10f, 4f, -8f, 8f), SharedBase.MinParts);
            Assert.NotNull(cut);
            Assert.Equal(5.99f, cut.MaxX, 3);
            Assert.All(theirs, p => Assert.False(cut.Contains(p.X, p.Z)));
        }
    }
}
