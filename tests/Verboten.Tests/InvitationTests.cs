using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class InvitationTests
    {
        private const ulong Owner = 76561198000000001UL;
        private const ulong Rion = 76561198000000002UL;
        private const ulong Other = 76561198000000003UL;

        [Fact]
        public void Yes_TakesTheInvitation_Once()
        {
            var invites = new Invitations();
            Assert.True(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "base", From = Owner }, 0f));
            var accepted = invites.Accept(Rion, 10f);
            Assert.NotNull(accepted);
            Assert.Equal("base", accepted.ClaimId);
            Assert.Equal(Owner, accepted.From);
            Assert.Equal("Rion", accepted.Name);
            Assert.Equal(Role.Friend, accepted.Role);
            Assert.Null(invites.Accept(Rion, 11f));
        }

        [Fact]
        public void Yes_WithoutInvitation_IsNothing()
        {
            var invites = new Invitations();
            Assert.True(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "base", From = Owner }, 0f));
            Assert.Null(invites.Accept(Other, 1f));
            Assert.NotNull(invites.Open(Rion, 1f));
        }

        [Fact]
        public void OneOpenInvitation_PerPlayer()
        {
            var invites = new Invitations();
            Assert.True(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "base", From = Owner }, 0f));
            Assert.False(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "base", From = Owner }, 5f));
            Assert.False(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "other", From = Other }, 5f));
            Assert.Equal("base", invites.Open(Rion, 5f).ClaimId);
            Assert.True(invites.Add(new Invitations.Invite { Player = Other, Name = "Other", ClaimId = "base", From = Owner }, 5f));
        }

        [Fact]
        public void Invitation_RunsOut()
        {
            var invites = new Invitations();
            Assert.True(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "base", From = Owner }, 0f));
            Assert.NotNull(invites.Open(Rion, Invitations.ValidFor));
            Assert.Null(invites.Accept(Rion, Invitations.ValidFor + 1f));
            Assert.True(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "other", From = Other }, Invitations.ValidFor + 2f));
            Assert.Equal("other", invites.Accept(Rion, Invitations.ValidFor + 3f).ClaimId);
        }

        [Fact]
        public void Drop_EndsTheInvitationsBetweenTwo_BothWays()
        {
            var invites = new Invitations();
            Assert.True(invites.Add(new Invitations.Invite { Player = Rion, From = Owner }, 0f));
            Assert.True(invites.Add(new Invitations.Invite { Player = Owner, From = Rion, Role = Role.Owner, ClaimId = "base" }, 0f));
            Assert.True(invites.Add(new Invitations.Invite { Player = Other, From = Owner }, 0f));
            invites.Drop(Rion, Owner);
            Assert.Null(invites.Open(Rion, 1f));
            Assert.Null(invites.Open(Owner, 1f));
            Assert.NotNull(invites.Open(Other, 1f));
            invites.Drop(Rion, Other);
            Assert.NotNull(invites.Open(Other, 1f));
        }

        [Fact]
        public void Handover_IsAnInvitationToo()
        {
            var invites = new Invitations();
            Assert.True(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "base", From = Owner, Role = Role.Owner, OwnerThen = Owner }, 0f));
            Assert.False(invites.Add(new Invitations.Invite { Player = Rion, Name = "Rion", ClaimId = "other", From = Other }, 1f));
            var accepted = invites.Accept(Rion, 2f);
            Assert.Equal(Role.Owner, accepted.Role);
            Assert.Equal(Owner, accepted.OwnerThen);
        }
    }
}
