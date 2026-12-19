using System.Text.Json;
using ElsaMina.Commands.Showdown;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.UserDetails;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Showdown;

public class UserDetailsActionTest
{
    private IUserDetailsManager _userDetailsManager;
    private IContext _context;
    private UserDetailsAction _action;

    [SetUp]
    public void SetUp()
    {
        _userDetailsManager = Substitute.For<IUserDetailsManager>();
        _context = Substitute.For<IContext>();
        _action = new UserDetailsAction(_userDetailsManager);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldDescribeAnOnlineUser_WithoutTheirPrivateRooms()
    {
        // Arrange
        _userDetailsManager.GetUserDetailsAsync("someplayer", Arg.Any<CancellationToken>()).Returns(new UserDetailsDto
        {
            UserId = "someplayer",
            Name = "Some Player",
            Group = "+",
            Avatar = "lucas",
            Status = "(Busy) laddering",
            Rooms = new Dictionary<string, UserDetailsRoomDto>
            {
                ["lobby"] = new(),
                ["@techcode"] = new(),
                ["#secretstaff"] = new() { IsPrivate = true },
                ["☆battle-gen9ou-123"] = new()
            }
        });

        // Act
        var result = await _action.ExecuteAsync(_context, User("Some Player"));

        // Assert
        Assert.That(result, Is.EqualTo("Some Player is online.\n" +
                                       "Status: (Busy) laddering\n" +
                                       "Global rank: +\n" +
                                       "Avatar: lucas\n" +
                                       "Rooms (a symbol before a room is their rank there): lobby, @techcode\n" +
                                       "Battles: battle-gen9ou-123"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSayTheUserIsOffline_WhenShowdownGivesNoRooms()
    {
        // Arrange
        _userDetailsManager.GetUserDetailsAsync("someplayer", Arg.Any<CancellationToken>())
            .Returns(new UserDetailsDto { UserId = "someplayer", Name = "Some Player" });

        // Act
        var result = await _action.ExecuteAsync(_context, User("someplayer"));

        // Assert
        Assert.That(result, Is.EqualTo("Some Player is offline."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldAskShowdownWithTheUserIdOnly()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, User("Some Player\\n/declare hi"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Showdown did not answer about someplayerdeclarehi."));
            await _userDetailsManager.Received(1).GetUserDetailsAsync("someplayerdeclarehi",
                Arg.Any<CancellationToken>());
        }
    }

    private static JsonElement User(string user) => JsonElement.Parse($$"""{ "user": "{{user}}" }""");
}
