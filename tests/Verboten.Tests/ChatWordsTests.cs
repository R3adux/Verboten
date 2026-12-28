using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class ChatWordsTests
    {
        [Theory]
        [InlineData("/claim", "")]
        [InlineData("/claim help", "help")]
        [InlineData("!claim guest Bob", "guest|Bob")]
        [InlineData("  /Claim   guest   Big  Bob ", "guest|Big|Bob")]
        [InlineData("/friend Bob", "friend|Bob")]
        [InlineData("/GUEST Bob", "guest|Bob")]
        [InlineData("/add Bob guest", "add|Bob|guest")]
        [InlineData("/remove Bob", "remove|Bob")]
        [InlineData("/yes", "yes")]
        [InlineData("/help 2", "help|2")]
        public void Commands(string text, string args) => Assert.Equal(args, string.Join("|", ChatWords.ArgsOf(text)));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("hello")]
        [InlineData("claim guest Bob")]
        [InlineData("/")]
        [InlineData("/ claim")]
        [InlineData("/claims")]
        [InlineData("/owner Bob")]
        [InlineData("/delete")]
        [InlineData("!yes")]
        [InlineData("!help")]
        [InlineData("see /claim help")]
        public void OrdinaryChat(string text) => Assert.Null(ChatWords.ArgsOf(text));

        [Theory]
        [InlineData("friend", "Bob", Role.Friend, "Bob")]
        [InlineData("guest", "Big Bob", Role.Guest, "Big Bob")]
        [InlineData("gast", "Bob", Role.Guest, "Bob")]
        [InlineData("freund", "", Role.Friend, "")]
        [InlineData("guest", "add Bob", Role.Guest, "Bob")]
        [InlineData("guest", "add", Role.Guest, "add")]
        [InlineData("guest", "friend", Role.Guest, "friend")]
        [InlineData("add", "Bob", Role.None, "Bob")]
        [InlineData("add", "", Role.None, "")]
        [InlineData("add", "Bob guest", Role.Guest, "Bob")]
        [InlineData("add", "Big Bob as guest", Role.Guest, "Big Bob")]
        [InlineData("add", "Bob as a Guest", Role.Guest, "Bob")]
        [InlineData("add", "Bob als Gast", Role.Guest, "Bob")]
        [InlineData("add", "guest Bob", Role.Guest, "Bob")]
        [InlineData("add", "friend Big Bob", Role.Friend, "Big Bob")]
        [InlineData("add", "Bob friend", Role.Friend, "Bob")]
        [InlineData("add", "guest", Role.Guest, "")]
        public void WhoAsWhat(string verb, string rest, Role role, string name)
        {
            Assert.Equal(role, ChatWords.WhoAsWhat(verb, rest, out string found));
            Assert.Equal(name, found);
        }
    }
}
