using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Calls the running game off.
/// </summary>
[NamedCommand("liarspokerend")]
public class EndLiarsPokerCommand : EndGameCommand<ILiarsPokerGame>
{
    protected override string ResourcePrefix => "liarspoker";
}
