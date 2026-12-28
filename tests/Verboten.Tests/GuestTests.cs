using System.Collections.Generic;
using System.IO;
using System.Linq;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class GuestTests
    {
        private static Claim First(ClaimStore store) => store.Index.Claims[0];

        [Fact]
        public void OnEveryBaseOfTheOwner_AlsoTheNextOne_ButNotTheOtherWayRound()
        {
            var store = new ClaimStore();
            store.Add(Make.Claim(0, 0));
            store.Add(Make.Claim(100, 0, owner: Make.Guest));
            Assert.True(store.AddGuest(Make.Owner, Make.Guest));
            Assert.False(store.AddGuest(Make.Owner, Make.Guest));
            store.Add(Make.Claim(200, 0));
            Assert.Equal(new[] { Role.Guest, Role.Owner, Role.Guest }, store.Index.Claims.Select(c => c.RoleOf(Make.Guest)));
            Assert.Equal(Role.None, store.Index.Claims[1].RoleOf(Make.Owner));
            Assert.Equal(Role.None, First(store).RoleOf(Make.Stranger));
            Assert.Equal(new[] { Make.Guest }, First(store).GuestIds());
            Assert.Empty(store.Index.Claims[1].GuestIds());
        }

        [Fact]
        public void StaysWhenTheLastBaseIsGone()
        {
            var store = new ClaimStore();
            var c = Make.Claim(0, 0);
            store.Add(c);
            store.AddGuest(Make.Owner, Make.Guest);
            store.Remove(c.Id);
            store.Add(Make.Claim(50, 0));
            Assert.Equal(Role.Guest, First(store).RoleOf(Make.Guest));
        }

        [Fact]
        public void AfterAHandover_TheGuestsOfTheNewOwnerCount()
        {
            var store = new ClaimStore();
            var c = Make.Claim(0, 0);
            store.Add(c);
            store.AddGuest(Make.Owner, Make.Guest);
            store.AddGuest(Make.Friend, Make.Stranger);
            store.Update(c.Id, x => x.OwnerId = Make.Friend);
            Assert.Equal(Role.None, First(store).RoleOf(Make.Guest));
            Assert.Equal(Role.Guest, First(store).RoleOf(Make.Stranger));
        }

        [Fact]
        public void AnEntryFromBefore_StaysOnItsClaim()
        {
            var store = new ClaimStore();
            store.Load(new[] { Make.WithMembers(), Make.Claim(100, 0) });
            Assert.Equal(new[] { Role.Guest, Role.None }, store.Index.Claims.Select(c => c.RoleOf(Make.Guest)));
            Assert.True(store.AddGuest(Make.Owner, Make.Guest));
            Assert.Equal(new[] { Role.Guest, Role.Guest }, store.Index.Claims.Select(c => c.RoleOf(Make.Guest)));
            Assert.Equal(new[] { Make.Guest }, First(store).GuestIds());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFriendship_OrItsEnd_ReplacesTheGuestEntries_BothWays(bool friends)
        {
            var store = new ClaimStore();
            var old = Make.Claim(0, 0);
            old.Members.Add(new ClaimMember { SteamId = Make.Friend });
            old.Members.Add(new ClaimMember { SteamId = Make.Stranger });
            store.Load(new[] { old, Make.Claim(100, 0, owner: Make.Friend) }, null, new[]
            {
                new GuestEntry { Owner = Make.Owner, Guest = Make.Friend }, new GuestEntry { Owner = Make.Friend, Guest = Make.Owner },
                new GuestEntry { Owner = Make.Owner, Guest = Make.Guest },
            });
            Assert.True(store.SetFriends(Make.Friend, Make.Owner, friends));
            var expected = friends ? Role.Friend : Role.None;
            Assert.Equal(expected, store.Index.Claims[0].RoleOf(Make.Friend));
            Assert.Equal(expected, store.Index.Claims[1].RoleOf(Make.Owner));
            Assert.Equal(Role.Guest, store.Index.Claims[0].RoleOf(Make.Guest));
            Assert.Equal(Role.Guest, store.Index.Claims[0].RoleOf(Make.Stranger));
            Assert.Single(store.Friends.GuestList());
            store.SetFriends(Make.Friend, Make.Owner, false);
            Assert.Equal(Role.None, store.Index.Claims[0].RoleOf(Make.Friend));
            Assert.False(store.SetFriends(Make.Friend, Make.Owner, false));
        }

        [Fact]
        public void HostsAndGuests()
        {
            var f = Friendships.None.WithGuest(Make.Owner, Make.Guest).WithGuest(Make.Friend, Make.Guest).WithGuest(Make.Owner, Make.Stranger);
            Assert.Equal(new[] { Make.Owner, Make.Friend }, f.HostsOf(Make.Guest));
            Assert.Equal(new[] { Make.Guest, Make.Stranger }, f.GuestsOf(Make.Owner));
            Assert.Empty(f.GuestsOf(Make.Guest));
            Assert.Empty(f.HostsOf(Make.Owner));
            Assert.Same(f, f.WithGuest(Make.Owner, Make.Guest));
            Assert.Same(f, f.WithGuest(Make.Owner, Make.Owner));
            Assert.Same(f, f.WithGuest(0, Make.Guest));
            Assert.Same(f, f.WithoutGuests(Make.Friend, Make.Stranger));
            Assert.Same(Friendships.None, Friendships.None.WithGuest(1, 2).WithoutGuests(2, 1));
        }

        [Fact]
        public void SurviveSaving_AndOldFilesHaveNone()
        {
            var store = new ClaimStore();
            store.Add(Make.Claim(0, 0));
            store.AddGuest(Make.Owner, Make.Guest);
            store.SetFriends(Make.Owner, Make.Friend, true);
            using var ms = new MemoryStream();
            ClaimFile.Write(ms, new ClaimFile { Claims = store.CopyForSave(), Friendships = store.Friends.ToList(), Guests = store.Friends.GuestList() });
            ms.Position = 0;
            var file = ClaimFile.Read(ms);
            var loaded = new ClaimStore();
            loaded.Load(file.Claims, file.Friendships, file.Guests);
            Assert.Equal(Role.Guest, First(loaded).RoleOf(Make.Guest));
            Assert.Equal(Role.Friend, First(loaded).RoleOf(Make.Friend));

            const string old = "<?xml version=\"1.0\"?><Verboten Format=\"1\"><Claim Id=\"a\" OwnerId=\"76561198000000001\"><Member SteamId=\"76561198000000003\" Role=\"Guest\" Name=\"Gina\" /></Claim></Verboten>";
            using var before = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(old));
            file = ClaimFile.Read(before);
            Assert.Empty(file.Guests);
            loaded.Load(file.Claims, file.Friendships, file.Guests);
            Assert.Equal(Role.Guest, First(loaded).RoleOf(Make.Guest));
        }
    }
}
