using System;
using System.Collections.Generic;
using System.IO;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class CommunityClaimTests
    {
        private const ulong Admin = Make.Owner, Visitor = Make.Stranger;
        private const ulong MinSteamId = 76561197960265728UL;

        private static Claim Community(float x = 0, float z = 0, float reach = 15f)
        {
            var c = Make.Claim(x, z, reach, Claim.ServerOwner);
            c.Friends = Friendships.None.With(Admin, Make.Friend);
            return c;
        }

        private static void WithAdmin(Action test)
        {
            var before = Claim.IsServerAdmin;
            Claim.IsServerAdmin = id => id == Admin;
            try { test(); }
            finally { Claim.IsServerAdmin = before; }
        }

        [Fact]
        public void ServerOwner_IsNoSteamId_AndNoIdOfAPlayerWithoutSteam()
        {
            Assert.True(Claim.ServerOwner < MinSteamId);
            Assert.True(Claim.ServerOwner > int.MaxValue);
            Assert.NotEqual(0UL, Claim.ServerOwner);
            Assert.True(Community().IsServerOwned);
            Assert.False(Make.Claim(0, 0).IsServerOwned);
        }

        [Fact]
        public void EveryoneIsAGuest_AdminsAndTheCommunityHaveEverything() => WithAdmin(() =>
        {
            var c = Community();
            c.Members.Add(new ClaimMember { SteamId = Make.Guest, Role = Role.Guest, Name = "Gina" });
            Assert.Equal(Role.Owner, c.RoleOf(Admin));
            Assert.Equal(Permission.All, c.PermissionsOf(Admin));
            Assert.Equal(Role.Owner, c.RoleOf(Claim.ServerOwner));
            Assert.Equal(Permission.All, c.PermissionsOf(Claim.ServerOwner));
            foreach (var id in new[] { Visitor, Make.Friend, Make.Guest })
            {
                Assert.Equal(Role.Guest, c.RoleOf(id));
                Assert.Equal(Permission.Entry | Permission.Doors, c.PermissionsOf(id));
            }
            Assert.Equal(Role.None, c.RoleOf(0));
            Assert.Equal(Permission.None, c.PermissionsOf(0));
        });

        [Fact]
        public void NoAdmins_EveryoneIsAGuest()
        {
            var c = Community();
            Assert.Equal(Role.Guest, c.RoleOf(Admin));
            Assert.Equal(Permission.Entry | Permission.Doors, c.PermissionsOf(Admin));
        }

        [Fact]
        public void TheCommunity_HasNoRightsOnPlayersClaims() => WithAdmin(() =>
        {
            var players = Make.WithMembers();
            Assert.Equal(Role.None, players.RoleOf(Claim.ServerOwner));
            Assert.Equal(Permission.None, players.PermissionsOf(Claim.ServerOwner));
            Assert.Equal(Role.None, Make.Claim(0, 0, owner: Visitor).RoleOf(Admin));
        });

        [Fact]
        public void Protection_OnACommunityClaim() => WithAdmin(() =>
        {
            var c = Community();
            var index = new ClaimIndex(new[] { c }, 1);
            Assert.Same(c, index.FirstBlockingNear(0, 0, 0, Visitor, Permission.Build));
            Assert.Same(c, index.FirstBlockingNear(0, 0, 0, Visitor, Permission.Containers));
            Assert.Same(c, index.FirstBlockingNear(20, 0, ClaimGeometry.Zone, Visitor, Permission.Mining));
            Assert.Null(index.FirstBlockingNear(0, 0, 0, Visitor, Permission.Entry));
            Assert.Null(index.FirstBlockingNear(0, 0, 0, Visitor, Permission.Doors));
            Assert.Same(c, index.FirstBlockingNear(0, 0, 0, Visitor, Permission.Use));
            Assert.Null(index.FirstBlockingNear(0, 0, 0, Admin, Permission.Build));
            Assert.Null(index.FirstBlockingNear(0, 0, 0, Claim.ServerOwner, Permission.Mining));
            Assert.Same(c, index.FirstBlockingNear(0, 0, 0, 0, Permission.Entry));
        });

        [Fact]
        public void KeepsTheGapToEveryPlayer_TouchesItsOwnClaims() => WithAdmin(() =>
        {
            var community = Community();
            var other = Community(40, 0);
            var adminsOwn = Make.Claim(40, 0, owner: Admin);
            adminsOwn.Friends = community.Friends;
            Assert.True(ClaimGeometry.MayTouch(community, other));
            Assert.False(ClaimGeometry.MayTouch(community, adminsOwn));
            Assert.False(ClaimGeometry.MayTouch(adminsOwn, community));
            Assert.Equal(ClaimGeometry.Gap, ClaimGeometry.GapBetween(community, adminsOwn));
        });

        [Fact]
        public void OwnerAndDefaultName_AreTheCommunity_InTheChosenLanguage()
        {
            var name = Claim.ServerName;
            var defaultName = Claim.ServerDefaultName;
            try
            {
                var c = Make.Claim(0, 0);
                c.OwnerId = Claim.ServerOwner;
                Assert.Equal("Server", c.OwnerName);
                Assert.Equal("Server base", c.DisplayName);
                Claim.ServerName = () => "Öffentlich";
                Claim.ServerDefaultName = () => "Öffentliche Basis";
                Assert.Equal("Öffentlich", c.OwnerName);
                Assert.Equal("Öffentliche Basis", c.DisplayName);
                c.Name = "Markt";
                Assert.Equal("Markt", c.DisplayName);
                c.OwnerId = Make.Friend;
                c.OwnerName = "Rion";
                c.Name = null;
                Assert.Equal("Rion", c.OwnerName);
                Assert.Equal("Rion's base", c.DisplayName);
            }
            finally
            {
                Claim.ServerName = name;
                Claim.ServerDefaultName = defaultName;
            }
        }

        [Fact]
        public void Saved_AndLoaded()
        {
            var c = Community();
            c.Name = "Markt";
            using var ms = new MemoryStream();
            ClaimFile.Write(ms, new ClaimFile { Claims = new List<Claim> { c } });
            ms.Position = 0;
            var r = ClaimFile.Read(ms).Claims[0];
            Assert.Equal(Claim.ServerOwner, r.OwnerId);
            Assert.True(r.IsServerOwned);
            Assert.Equal("Markt", r.DisplayName);
            Assert.Equal(Claim.ServerName(), r.OwnerName);
            Assert.Equal(c.MinX, r.MinX);
            Assert.Equal(c.MaxZ, r.MaxZ);
        }

        [Fact]
        public void Map_ShowsItAsSomeoneElses_ForAdminsToo() => WithAdmin(() =>
        {
            var map = SiteMap.Build(Admin, 0, 0, new[] { Community(0, 0, 8f) }, Friendships.None,
                new[] { (5f, 5f, Claim.ServerOwner) }, null);
            int claimCells = 0, buildings = 0;
            foreach (var m in map)
            {
                if (m.What == SiteMap.What.Claim) { claimCells++; Assert.Equal(SiteMap.Whose.Other, m.Whose); }
                if (m.What == SiteMap.What.Building) { buildings++; Assert.Equal(SiteMap.Whose.Other, m.Whose); }
            }
            Assert.True(claimCells > 0);
            Assert.Equal(1, buildings);
        });
    }
}
