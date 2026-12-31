using System.Collections.Generic;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class GeometryTests
    {
        private static readonly List<LandingZone> NoZones = new List<LandingZone>();
        private static readonly List<Claim> NoClaims = new List<Claim>();

        [Fact]
        public void LandingZone_IsSpawnRadiusPlus20_ClaimsKeepSpawnRadiusPlus10()
        {
            var zone = new LandingZone { X = 0, Z = 0, SpawnRadius = 30 };
            Assert.Equal(50f, zone.ProtectedRadius);
            Assert.Equal(40f, zone.ClaimRadius);
            var p = ClaimGeometry.Check(Make.Claim(41, 0, 5), NoClaims, new[] { zone });
            Assert.NotNull(p);
            Assert.Contains("4 m too close to the landing zone", p.Reason);
            Assert.Equal("west", ClaimGeometry.Compass(p.MoveX, p.MoveZ));
            Assert.Null(ClaimGeometry.Check(Make.Claim(45, 0, 5), NoClaims, new[] { zone }));
        }

        [Fact]
        public void Gap_10m_RequiredAndDirectionSuggested()
        {
            var other = Make.Claim(0, 0, 5, owner: Make.Friend);
            var near = Make.Claim(16, 0, 5);
            var p = ClaimGeometry.Check(near, new[] { other }, NoZones);
            Assert.NotNull(p);
            Assert.Equal("west", ClaimGeometry.Compass(p.MoveX, p.MoveZ));
            Assert.Null(ClaimGeometry.Check(Make.Claim(20, 0, 5), new[] { other }, NoZones));
        }

        [Theory]
        [InlineData(0, -1, "north")]
        [InlineData(-1, -1, "north-east")]
        [InlineData(-1, 0, "east")]
        [InlineData(0, 1, "south")]
        [InlineData(1, 0, "west")]
        [InlineData(1, -1, "north-west")]
        public void Compass(float dx, float dz, string expected) => Assert.Equal(expected, ClaimGeometry.Compass(dx, dz));

        [Fact]
        public void ShrinkToClear_CutsTheCheapestSide()
        {
            var abandoned = Make.Claim(0, 0, 20);
            abandoned.State = ClaimState.Abandoned;
            Assert.True(ClaimGeometry.ShrinkToClear(abandoned, 15, 25, -5, 5, ClaimGeometry.Gap));
            Assert.Equal(5f, abandoned.MaxX);
            Assert.Equal(-20f, abandoned.MinX);
            Assert.True(abandoned.Bounds.GapTo(new Box(15, 25, -5, 5)) >= ClaimGeometry.Gap);
        }

        [Fact]
        public void ShrinkToClear_StructurePointInside()
        {
            var c = Make.Claim(0, 0, 20);
            Assert.True(ClaimGeometry.ShrinkToClear(c, 15, 15, 0, 0, 0f));
            Assert.False(c.Contains(15, 0));
            Assert.True(c.Contains(0, 0));
        }

        [Fact]
        public void ShrinkToClear_FailsWhenTooCloseToAnchor()
        {
            var c = Make.Claim(0, 0, 20);
            Assert.False(ClaimGeometry.ShrinkToClear(c, 2, 8, -8, 8, ClaimGeometry.Gap));
        }
    }

    public class FollowBaseTests
    {
        private static readonly List<LandingZone> NoZones = new List<LandingZone>();
        private static readonly List<Claim> NoClaims = new List<Claim>();

        [Fact]
        public void CoversTheBasePlus5m()
        {
            var c = Make.Claim(0, 0, 5);
            Assert.True(ClaimGeometry.GrowToCover(c, -12, 8, -3, 20, NoClaims, NoZones, null));
            Assert.Equal(-17f, c.MinX, 3); Assert.Equal(13f, c.MaxX, 3);
            Assert.Equal(-8f, c.MinZ, 3); Assert.Equal(25f, c.MaxZ, 3);
        }

        [Fact]
        public void NeverShrinks()
        {
            var c = Make.Claim(0, 0, 15);
            Assert.False(ClaimGeometry.GrowToCover(c, -2, 2, -2, 2, NoClaims, NoZones, null));
            Assert.Equal(30f, c.Width, 3);
        }

        [Fact]
        public void StopsAt50x50_GrowingEvenly()
        {
            var c = Make.Claim(0, 0, 5);
            ClaimGeometry.GrowToCover(c, -40, 40, 0, 0, NoClaims, NoZones, null);
            Assert.Equal(50f, c.Width, 3);
            Assert.Equal(-25f, c.MinX, 3); Assert.Equal(25f, c.MaxX, 3);
        }

        [Fact]
        public void NeverFurtherThan45mFromTheAnchor()
        {
            var c = Make.Claim(0, 0, 5);
            ClaimGeometry.GrowToCover(c, 0, 60, 0, 0, NoClaims, NoZones, null);
            Assert.Equal(45f, c.MaxX, 3);
        }

        [Fact]
        public void KeepsTheGapToOtherClaims()
        {
            var other = Make.Claim(35, 0, 5, owner: Make.Friend);
            var c = Make.Claim(0, 0, 5);
            ClaimGeometry.GrowToCover(c, 0, 40, 0, 0, new[] { other }, NoZones, null);
            Assert.Equal(20f, c.MaxX, 3);
        }

        [Fact]
        public void StaysOutOfTheLandingZone()
        {
            var zone = new LandingZone { X = 40, Z = 0, SpawnRadius = 10 };
            var c = Make.Claim(0, 0, 5);
            ClaimGeometry.GrowToCover(c, 0, 30, 0, 0, NoClaims, new[] { zone }, null);
            Assert.Equal(20f, c.MaxX, 3);
        }

        [Fact]
        public void StopsBeforeOtherPlayersStructures()
        {
            var c = Make.Claim(0, 0, 5);
            ClaimGeometry.GrowToCover(c, 0, 20, 0, 0, NoClaims, NoZones, new[] { (12f, 0f) });
            Assert.True(c.MaxX < 12f && c.MaxX >= 11f);
            Assert.False(c.Contains(12f, 0f));
            Assert.Equal(-5f, c.MinX, 3);
        }

        [Fact]
        public void OtherPlayersStructures_AlreadyInside_StopNothing()
        {
            var c = Make.Claim(0f, 0f, 15f);
            Assert.True(ClaimGeometry.GrowToCover(c, 0f, 20f, 0f, 0f, new List<Claim>(), new List<LandingZone>(), new[] { (12f, 3f), (-14f, -14f) }));
            Assert.Equal((-15f, 25f, -15f, 15f), (c.MinX, c.MaxX, c.MinZ, c.MaxZ));
        }

        [Fact]
        public void KeepsOtherPlayersBuildingsOutOfTheZone()
        {
            var c = Make.Claim(0, 0, 5);
            ClaimGeometry.GrowToCover(c, 0, 40, 0, 0, NoClaims, NoZones, new[] { (30f, 0f) });
            Assert.True(c.MaxX < 20f && c.MaxX >= 19f);
            Assert.False(c.Near(30f, 0f, ClaimGeometry.Zone));
        }
    }
}

namespace Verboten.Tests
{
    public class ShrinkTests
    {
        [Fact]
        public void ShrinksToWhatStands_Plus5m()
        {
            var c = Make.Claim(0, 0, 5);
            c.MaxX = 45; c.MaxZ = 20;
            Assert.True(ClaimGeometry.ShrinkToBase(c, new[] { (0f, 0f), (10f, 2f) }));
            Assert.Equal(15f, c.MaxX, 3);
            Assert.Equal(-5f, c.MinX, 3);
            Assert.Equal(-5f, c.MinZ, 3);
            Assert.Equal(7f, c.MaxZ, 3);
        }

        [Fact]
        public void NeverCloserThan5mToTheAnchor()
        {
            var c = Make.Claim(0, 0, 20);
            Assert.True(ClaimGeometry.ShrinkToBase(c, new (float, float)[0]));
            Assert.Equal((-5f, 5f, -5f, 5f), (c.MinX, c.MaxX, c.MinZ, c.MaxZ));
        }

        [Fact]
        public void NeverGrows_AndOnlyWhatIsInsideCounts()
        {
            var c = Make.Claim(0, 0, 5);
            Assert.False(ClaimGeometry.ShrinkToBase(c, new[] { (4f, 0f) }));
            Assert.Equal(5f, c.MaxX, 3);
            var big = Make.Claim(0, 0, 15);
            Assert.True(ClaimGeometry.ShrinkToBase(big, new[] { (30f, 0f) }));
            Assert.Equal(5f, big.MaxX, 3);
        }

        [Fact]
        public void LessThan1m_IsLeftAlone()
        {
            var c = Make.Claim(0, 0, 5);
            c.MaxX = 15.5f;
            Assert.False(ClaimGeometry.ShrinkToBase(c, new[] { (10f, 0f) }));
            Assert.Equal(15.5f, c.MaxX, 3);
        }

        [Fact]
        public void ClaimTouchingAnOwnOne_KeepsItsEdge()
        {
            var c = Make.Claim(48, 0, 5);
            c.MinX = 45; c.MaxX = 60;
            Assert.True(ClaimGeometry.ShrinkToBase(c, new[] { (50f, 0f) }));
            Assert.Equal(45f, c.MinX, 3);
            Assert.Equal(55f, c.MaxX, 3);
        }
    }

    public class RegrowTests
    {
        private static readonly List<LandingZone> NoZones = new List<LandingZone>();
        private static readonly List<Claim> NoClaims = new List<Claim>();

        private static readonly (float X, float Z)[] BaseAtTheLandingZone =
        {
            (303, -267), (303, -265), (301, -265), (301, -267), (301, -269), (303, -269), (299, -265), (299, -267), (299, -269),
            (301, -263), (301, -261), (301, -259), (301, -257), (301, -255), (303, -257), (303, -255), (299, -255), (299, -257),
            (303, -253), (301, -253), (299, -253), (297, -255), (295, -255), (293, -255), (305, -255), (307, -255), (309, -255),
            (309, -253), (309, -257), (311, -257), (311, -255), (311, -253), (309, -251), (311, -251), (313, -251), (313, -253),
            (313, -255), (313, -257), (311, -259), (309, -259), (301, -251), (301, -249), (301, -247),
        };

        private static Claim Saved(float minX, float maxX, float minZ, float maxZ, float anchorX = 0, float anchorZ = 0)
        {
            var c = Make.Claim(anchorX, anchorZ, 5);
            c.MinX = minX; c.MaxX = maxX; c.MinZ = minZ; c.MaxZ = maxZ;
            return c;
        }

        [Fact]
        public void ABaseTheLandingZoneCutOff_IsCoveredCompletely()
        {
            var zone = new LandingZone { X = 347, Z = -281, SpawnRadius = 20 };
            var c = Saved(288, 314, -258, -242, 309, -253);
            Assert.Contains(BaseAtTheLandingZone, f => !c.Contains(f.X, f.Z));
            Assert.True(ClaimGeometry.GrowToEach(c, BaseAtTheLandingZone, NoClaims, new[] { zone }, null));
            Assert.All(BaseAtTheLandingZone, f => Assert.True(c.Contains(f.X, f.Z)));
            Assert.Equal(288f, c.MinX, 3); Assert.Equal(318f, c.MaxX, 3);
            Assert.Equal(-273f, c.MinZ, 3); Assert.Equal(-242f, c.MaxZ, 3);
            Assert.True(c.DistanceTo(zone.X, zone.Z) >= zone.ClaimRadius);
        }

        [Fact]
        public void NothingOutside_NothingChanges()
        {
            var c = Saved(-15, 15, -15, 15);
            Assert.False(ClaimGeometry.GrowToEach(c, new[] { (0f, 0f), (10f, 10f), (-10f, 3f) }, NoClaims, NoZones, null));
            Assert.Equal(30f, c.Width, 3); Assert.Equal(30f, c.Depth, 3);
        }

        [Fact]
        public void WhatItCannotReach_LeavesItAsItIs()
        {
            var c = Saved(-15, 15, -15, 15);
            Assert.False(ClaimGeometry.GrowToEach(c, new[] { (44f, 0f) }, NoClaims, NoZones, null));
            Assert.Equal(15f, c.MaxX, 3);
            Assert.False(ClaimGeometry.GrowToEach(c, new[] { (24f, 0f) }, NoClaims, NoZones, new[] { (18f, 0f) }));
            Assert.Equal(15f, c.MaxX, 3);
            var theirs = Make.Claim(35, 0, 5, owner: Make.Friend);
            Assert.False(ClaimGeometry.GrowToEach(c, new[] { (24f, 0f) }, new[] { theirs }, NoZones, null));
            Assert.Equal(15f, c.MaxX, 3);
        }

        [Fact]
        public void TooFarApart_TheNearerOneCounts()
        {
            var c = Saved(-5, 5, -5, 5);
            Assert.True(ClaimGeometry.GrowToEach(c, new[] { (-40f, 0f), (30f, 0f) }, NoClaims, NoZones, null));
            Assert.Equal(35f, c.MaxX, 3);
            Assert.Equal(-5f, c.MinX, 3);
        }
    }

    public class AdjoiningClaimTests
    {
        private static readonly List<LandingZone> NoZones = new List<LandingZone>();
        private static readonly List<Claim> NoClaims = new List<Claim>();

        [Fact]
        public void SameOwnersClaims_MayTouch_OthersNeedTheGap()
        {
            var a = Make.Claim(0, 0, 5);
            var mine = Make.Claim(10, 0, 5);
            Assert.Null(ClaimGeometry.Check(mine, new[] { a }, NoZones));
            var theirs = Make.Claim(10, 0, 5, owner: Make.Friend);
            Assert.NotNull(ClaimGeometry.Check(theirs, new[] { a }, NoZones));
            var overlapping = Make.Claim(5, 0, 5);
            Assert.NotNull(ClaimGeometry.Check(overlapping, new[] { a }, NoZones));
        }

        [Fact]
        public void SameOwner_Apart_WhenTouching_NotWhenOverlapping()
        {
            var a = Make.Claim(0, 0, 5);
            var overlapping = Make.Claim(7, 0, 5);
            Assert.True(ClaimGeometry.Apart(a, Make.Claim(10, 0, 5)));
            Assert.False(ClaimGeometry.Apart(a, overlapping));
            overlapping.State = ClaimState.Abandoned;
            Assert.False(ClaimGeometry.ShrinkToClear(overlapping, a));
        }

        [Fact]
        public void NewClaimNextToAFullOne_StartsAtItsEdge()
        {
            var full = Make.Claim(0, 0, 25);
            var next = Make.Claim(28, 0, 5);
            Assert.Null(ClaimGeometry.StartAround(next, new[] { full }, NoZones));
            Assert.Equal(25f, next.MinX, 3);
            Assert.Equal(33f, next.MaxX, 3);
            Assert.Equal(-5f, next.MinZ, 3);
            Assert.Equal(5f, next.MaxZ, 3);
            Assert.Null(ClaimGeometry.Check(next, new[] { full }, NoZones));
        }

        [Fact]
        public void NewClaimNextToAFullOne_TouchesItFromAHalfMeterToo()
        {
            var full = Make.Claim(0, 0, 25);
            var next = Make.Claim(26.5f, 0, 5);
            Assert.Null(ClaimGeometry.StartAround(next, new[] { full }, NoZones));
            Assert.Equal(25f, next.MinX, 3);
            Assert.Equal(0f, next.GapTo(full), 3);
            Assert.False(next.Overlaps(full));
            Assert.Equal(31.5f, next.MaxX, 3);
            Assert.Equal(-5f, next.MinZ, 3);
            Assert.Equal(5f, next.MaxZ, 3);
        }

        [Fact]
        public void NewClaimNextToSomeoneElses_StartsAtThe10mLine()
        {
            var theirs = Make.Claim(0, 0, 25, owner: Make.Friend);
            var next = Make.Claim(37, 0, 5);
            Assert.Null(ClaimGeometry.StartAround(next, new[] { theirs }, NoZones));
            Assert.Equal(35f, next.MinX, 3);
            Assert.Equal(42f, next.MaxX, 3);
            Assert.Null(ClaimGeometry.Check(next, new[] { theirs }, NoZones));
        }

        [Fact]
        public void Autolathe_MayStandWhereBuildingIsAllowed()
        {
            var theirs = Make.Claim(0, 0, 25, owner: Make.Friend);
            var atLine = Make.Claim(35, 0, 5);
            Assert.Null(ClaimGeometry.StartAround(atLine, new[] { theirs }, NoZones));
            Assert.Equal(35f, atLine.MinX, 3);
            Assert.Equal(40f, atLine.MaxX, 3);
            var tooClose = Make.Claim(33, 0, 5);
            var p = ClaimGeometry.StartAround(tooClose, new[] { theirs }, NoZones);
            Assert.NotNull(p);
            Assert.Equal(2, p.Meters);
            Assert.Equal(28f, tooClose.MinX, 3);
        }

        [Fact]
        public void NewClaimAtTheLandingZone_StartsAtItsEdge()
        {
            var zone = new LandingZone { X = 0, Z = 0, SpawnRadius = 30 };
            var near = Make.Claim(42, 0, 5);
            Assert.Null(ClaimGeometry.StartAround(near, NoClaims, new[] { zone }));
            Assert.Equal(40f, near.MinX, 3);
            Assert.Equal(47f, near.MaxX, 3);
            Assert.NotNull(ClaimGeometry.StartAround(Make.Claim(38, 0, 5), NoClaims, new[] { zone }));
        }

        [Fact]
        public void CouldReach_TellsFullFromBlocked()
        {
            var small = Make.Claim(0, 0, 5);
            Assert.True(ClaimGeometry.CouldReach(small, 30, 0));
            Assert.False(ClaimGeometry.CouldReach(small, 50, 0));
            Assert.Equal(5f, small.MaxX, 3);
            var full = Make.Claim(0, 0, 25);
            Assert.False(ClaimGeometry.CouldReach(full, 30, 0));
            Assert.True(ClaimGeometry.CouldReach(full, 20, 20));
        }

        [Fact]
        public void Outline_TwoTouchingClaims_AreOneArea()
        {
            var a = Make.Claim(0, 0, 5);
            a.MaxX = 15;
            var b = Make.Claim(0, 10, 5);
            Assert.Equal(6, ClaimGeometry.OutlineCorners(new List<Box> { a.Bounds, b.Bounds }).Count);
            Assert.Single(ClaimGeometry.TouchingGroups(new List<Claim> { a, b }));
        }
    }
}

namespace Verboten.Tests
{
    public class MutualFriendTests
    {
        private static readonly List<LandingZone> NoZones = new List<LandingZone>();

        private static (Claim Mine, Claim Theirs) Neighbours(bool friends)
        {
            var mine = Make.Claim(0, 0, 10);
            var theirs = Make.Claim(30, 0, 10, owner: Make.Friend);
            mine.Friends = theirs.Friends = friends ? Friendships.None.With(Make.Owner, Make.Friend) : Friendships.None;
            return (mine, theirs);
        }

        [Fact]
        public void MutualFriends_MayTouch_NeverOverlap()
        {
            var (mine, theirs) = Neighbours(friends: true);
            Assert.True(ClaimGeometry.MayTouch(mine, theirs));
            mine.MaxX = 20f;
            Assert.Null(ClaimGeometry.Check(mine, new[] { theirs }, NoZones));
            Assert.True(ClaimGeometry.Apart(mine, theirs));
            mine.MaxX = 21f;
            Assert.NotNull(ClaimGeometry.Check(mine, new[] { theirs }, NoZones));
        }

        [Fact]
        public void NotFriends_KeepTheGap_GuestsDoNotCount()
        {
            var (mine, theirs) = Neighbours(friends: false);
            Assert.False(ClaimGeometry.MayTouch(mine, theirs));
            mine.MaxX = 15f;
            Assert.NotNull(ClaimGeometry.Check(mine, new[] { theirs }, NoZones));
            var guests = Neighbours(friends: false);
            guests.Mine.Members.Add(new ClaimMember { SteamId = Make.Friend, Role = Role.Guest, Name = "Fred" });
            guests.Theirs.Members.Add(new ClaimMember { SteamId = Make.Owner, Role = Role.Guest, Name = "Bob" });
            Assert.False(ClaimGeometry.MayTouch(guests.Mine, guests.Theirs));
        }

        [Fact]
        public void NewClaim_KnowsTheFriendshipThroughTheOther()
        {
            var (mine, theirs) = Neighbours(friends: true);
            mine.Friends = Friendships.None;
            Assert.True(ClaimGeometry.MayTouch(mine, theirs));
            Assert.True(ClaimGeometry.MayTouch(theirs, mine));
        }

        [Fact]
        public void MutualFriends_GrowIntoTheStrip()
        {
            var (mine, theirs) = Neighbours(friends: true);
            Assert.True(ClaimGeometry.GrowToCover(mine, 17, 17, 0, 0, new[] { theirs }, NoZones, null));
            Assert.Equal(20f, mine.MaxX, 3);
            var (apart, them) = Neighbours(friends: false);
            Assert.False(ClaimGeometry.GrowToCover(apart, 17, 17, 0, 0, new[] { them }, NoZones, null));
            Assert.Equal(10f, apart.MaxX, 3);
        }

        [Fact]
        public void FriendshipEnded_TouchingClaimsStay_AndGrowElsewhere()
        {
            var (mine, theirs) = Neighbours(friends: false);
            mine.MaxX = 20f;
            Assert.True(ClaimGeometry.GrowToCover(mine, 0, 0, 12, 12, new[] { theirs }, NoZones, null));
            Assert.Equal(17f, mine.MaxZ, 3);
            Assert.False(ClaimGeometry.GrowToCover(mine, 25, 25, 0, 0, new[] { theirs }, NoZones, null));
            Assert.Equal(20f, mine.MaxX, 3);
        }

        [Fact]
        public void FriendshipEnded_CloserClaims_DoNotComeCloser()
        {
            var (mine, theirs) = Neighbours(friends: false);
            mine.MaxX = 16f;
            Assert.False(ClaimGeometry.GrowToCover(mine, 14, 14, 0, 0, new[] { theirs }, NoZones, null));
            Assert.Equal(16f, mine.MaxX, 3);
            Assert.True(ClaimGeometry.GrowToCover(mine, -14, -14, 0, 0, new[] { theirs }, NoZones, null));
            Assert.Equal(-19f, mine.MinX, 3);
        }
    }
}
