using ElsaMina.Commands.Games.LiarsPoker;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.LiarsPoker;

/// <summary>
/// The commands behind the buttons of a player's page, which arrive as <c>roomid, argument</c> in private.
/// </summary>
[TestFixture]
public class LiarsPokerMoveCommandsTest
{
    private static readonly int[] ThirdDie = [3];
    private static readonly int[] FirstAndFourthDice = [1, 4];

    private IRoomsManager _roomsManager;
    private ILiarsPokerGame _game;
    private IContext _context;
    private IUser _sender;

    [SetUp]
    public void SetUp()
    {
        _game = Substitute.For<ILiarsPokerGame>();
        _game.RollAsync(Arg.Any<IUser>(), Arg.Any<IReadOnlyList<int>>(), Arg.Any<bool>())
            .Returns((LiarsPokerRejection)null);
        _game.HideAsync(Arg.Any<IUser>(), Arg.Any<IReadOnlyList<int>>()).Returns((LiarsPokerRejection)null);
        _game.BidAsync(Arg.Any<IUser>(), Arg.Any<LiarsPokerHand>()).Returns((LiarsPokerRejection)null);

        var room = Substitute.For<IRoom>();
        room.Game.Returns(_game);
        _roomsManager = Substitute.For<IRoomsManager>();
        _roomsManager.GetRoom("myroom").Returns(room);

        _sender = Substitute.For<IUser>();
        _context = Substitute.For<IContext>();
        _context.IsPrivateMessage.Returns(true);
        _context.Sender.Returns(_sender);
    }

    private Task RunAsync(LiarsPokerMoveCommand command, string target)
    {
        _context.Target.Returns(target);
        return command.RunAsync(_context);
    }

    [TestCase("myroom, cup 1 4", true)]
    [TestCase("myroom, open 1 4", false)]
    [TestCase("myroom,  OPEN  1  4 ", false)]
    public async Task Test_Roll_ShouldReadThePlaceThenTheDice(string target, bool isHidden)
    {
        await RunAsync(new RollLiarsPokerCommand(_roomsManager), target);

        await _game.Received(1).RollAsync(_sender,
            Arg.Is<IReadOnlyList<int>>(dice => dice.SequenceEqual(FirstAndFourthDice)), isHidden);
    }

    [TestCase("myroom, 1 4")]
    [TestCase("myroom, cup")]
    [TestCase("myroom, ")]
    public async Task Test_Roll_ShouldExplainTheSyntax_WhenThePlaceOrTheDiceAreMissing(string target)
    {
        await RunAsync(new RollLiarsPokerCommand(_roomsManager), target);

        _context.Received(1).ReplyLocalizedMessage("liarspoker_roll_syntax", Arg.Any<object[]>());
        await _game.DidNotReceiveWithAnyArgs().RollAsync(default, default, default);
    }

    [Test]
    public async Task Test_Hide_ShouldReadTheDice()
    {
        await RunAsync(new HideLiarsPokerCommand(_roomsManager), "myroom, 3");

        await _game.Received(1).HideAsync(_sender,
            Arg.Is<IReadOnlyList<int>>(dice => dice.SequenceEqual(ThirdDie)));
    }

    [Test]
    public async Task Test_Bid_ShouldReadTheHandFromItsDice()
    {
        await RunAsync(new BidLiarsPokerCommand(_roomsManager), "myroom, 44422");

        await _game.Received(1).BidAsync(_sender, LiarsPokerHand.Parse("44422"));
    }

    [Test]
    public async Task Test_Bid_ShouldExplainHowToWriteAHand_WhenItCannotBeRead()
    {
        await RunAsync(new BidLiarsPokerCommand(_roomsManager), "myroom, brelan");

        _context.Received(1).ReplyLocalizedMessage("liarspoker_bid_unknown", Arg.Any<object[]>());
        await _game.DidNotReceiveWithAnyArgs().BidAsync(default, default);
    }

    [Test]
    public async Task Test_Bid_ShouldPassOnWhyTheGameRefusedIt()
    {
        _game.BidAsync(_sender, Arg.Any<LiarsPokerHand>())
            .Returns(new LiarsPokerRejection("liarspoker_bid_too_low", "Pair of 5s"));

        await RunAsync(new BidLiarsPokerCommand(_roomsManager), "myroom, 33");

        _context.Received(1).ReplyLocalizedMessage("liarspoker_bid_too_low", "Pair of 5s");
    }

    // The buttons of these commands send the room id with nothing after the comma.
    [TestCase("myroom, ")]
    [TestCase("myroom")]
    public async Task Test_CommandsWithoutArgument_ShouldOnlyNeedTheRoom(string target)
    {
        await RunAsync(new AcceptLiarsPokerCommand(_roomsManager), target);
        await RunAsync(new ChallengeLiarsPokerCommand(_roomsManager), target);
        await RunAsync(new LookLiarsPokerCommand(_roomsManager), target);
        await RunAsync(new ChangeLiarsPokerDirectionCommand(_roomsManager), target);

        await _game.Received(1).AcceptAsync(_sender);
        await _game.Received(1).ChallengeAsync(_sender);
        await _game.Received(1).LookAsync(_sender);
        await _game.Received(1).ChangeDirectionAsync(_sender);
    }
}
