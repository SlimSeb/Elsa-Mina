using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Takes a seat in the game running in the room.
/// </summary>
[NamedCommand("liarspokerjoin", Aliases = ["lpj"])]
public class JoinLiarsPokerCommand : JoinGameCommand<ILiarsPokerGame>
{
    protected override string ResourcePrefix => "liarspoker";
}
