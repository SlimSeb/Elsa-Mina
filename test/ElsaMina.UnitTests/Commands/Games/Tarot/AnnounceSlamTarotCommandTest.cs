using ElsaMina.Commands.Games.Tarot;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Games;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.Tarot;

[TestFixture]
public class AnnounceSlamTarotCommandTest
{
    private IRoomsManager _roomsManager;
    private AnnounceSlamTarotCommand _command;
    private IContext _context;
    private IRoom _room;
    private ITarotGame _game;
    private IUser _sender;

    [SetUp]
    public void SetUp()
    {
        _roomsManager = Substitute.For<IRoomsManager>();
        _context = Substitute.For<IContext>();
        _room = Substitute.For<IRoom>();
        _game = Substitute.For<ITarotGame>();
        _sender = Substitute.For<IUser>();

        _room.Game.Returns(_game);
        _context.Sender.Returns(_sender);
        _context.IsPrivateMessage.Returns(true);
        _roomsManager.GetRoom("testroom").Returns(_room);

        _command = new AnnounceSlamTarotCommand(_roomsManager);
    }

    private void TypeInRoom(string target)
    {
        _context.IsPrivateMessage.Returns(false);
        _context.Room.Returns(_room);
        _context.Target.Returns(target);
    }

    /// <summary>
    /// The slam button sends the room id followed by an empty argument.
    /// </summary>
    [TestCase("testroom,")]
    [TestCase("testroom, ")]
    public async Task Test_RunAsync_ShouldOnlyAskForConfirmation_WhenSentWithoutArgument(string target)
    {
        _context.Target.Returns(target);

        await _command.RunAsync(_context);

        await _game.Received(1).AnnounceSlamAsync(_sender, false);
        await _game.DidNotReceive().AnnounceSlamAsync(Arg.Any<IUser>(), true);
        await _game.DidNotReceive().CancelSlamAsync(Arg.Any<IUser>());
    }

    [TestCase("testroom, confirm")]
    [TestCase("testroom,confirm")]
    [TestCase("testroom, CONFIRM")]
    [TestCase("testroom,  Confirm  ")]
    public async Task Test_RunAsync_ShouldAnnounce_WhenConfirmed(string target)
    {
        _context.Target.Returns(target);

        await _command.RunAsync(_context);

        await _game.Received(1).AnnounceSlamAsync(_sender, true);
        await _game.DidNotReceive().AnnounceSlamAsync(Arg.Any<IUser>(), false);
        await _game.DidNotReceive().CancelSlamAsync(Arg.Any<IUser>());
    }

    [TestCase("testroom, cancel")]
    [TestCase("testroom,cancel")]
    [TestCase("testroom, CANCEL")]
    public async Task Test_RunAsync_ShouldCancel_WhenCancelled(string target)
    {
        _context.Target.Returns(target);

        await _command.RunAsync(_context);

        await _game.Received(1).CancelSlamAsync(_sender);
        await _game.DidNotReceive().AnnounceSlamAsync(Arg.Any<IUser>(), Arg.Any<bool>());
    }

    /// <summary>
    /// Only the exact word announces: anything else, even a yes, asks again.
    /// </summary>
    [TestCase("testroom, yes")]
    [TestCase("testroom, oui")]
    [TestCase("testroom, confirmed")]
    public async Task Test_RunAsync_ShouldOnlyAskForConfirmation_WhenTheArgumentIsUnknown(string target)
    {
        _context.Target.Returns(target);

        await _command.RunAsync(_context);

        await _game.Received(1).AnnounceSlamAsync(_sender, false);
        await _game.DidNotReceive().AnnounceSlamAsync(Arg.Any<IUser>(), true);
    }

    [Test]
    public async Task Test_RunAsync_ShouldOnlyAskForConfirmation_WhenTypedInRoom()
    {
        TypeInRoom(string.Empty);

        await _command.RunAsync(_context);

        await _game.Received(1).AnnounceSlamAsync(_sender, false);
        await _game.DidNotReceive().AnnounceSlamAsync(Arg.Any<IUser>(), true);
    }

    [Test]
    public async Task Test_RunAsync_ShouldAnnounce_WhenConfirmedInRoom()
    {
        TypeInRoom("confirm");

        await _command.RunAsync(_context);

        await _game.Received(1).AnnounceSlamAsync(_sender, true);
    }

    [Test]
    public async Task Test_RunAsync_ShouldCancel_WhenCancelledInRoom()
    {
        TypeInRoom("cancel");

        await _command.RunAsync(_context);

        await _game.Received(1).CancelSlamAsync(_sender);
    }

    [Test]
    public async Task Test_RunAsync_ShouldDoNothing_WhenTheRoomHasNoTarotGame()
    {
        _room.Game.Returns(Substitute.For<IGame>());
        _context.Target.Returns("testroom, confirm");

        await _command.RunAsync(_context);

        await _game.DidNotReceive().AnnounceSlamAsync(Arg.Any<IUser>(), Arg.Any<bool>());
        await _game.DidNotReceive().CancelSlamAsync(Arg.Any<IUser>());
    }

    [Test]
    public async Task Test_RunAsync_ShouldDoNothing_WhenTheRoomIsUnknown()
    {
        _context.Target.Returns("otherroom, confirm");

        await _command.RunAsync(_context);

        await _game.DidNotReceive().AnnounceSlamAsync(Arg.Any<IUser>(), Arg.Any<bool>());
    }
}
