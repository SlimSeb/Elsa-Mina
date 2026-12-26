using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Closes the lobby and opens the first round.
/// </summary>
[NamedCommand("liarspokerstart", Aliases = ["liarspokerbegin"])]
public class BeginLiarsPokerCommand : BeginGameCommand<ILiarsPokerGame>
{
    protected override string ResourcePrefix => "liarspoker";
}
