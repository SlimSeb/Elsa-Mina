using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Gives a seat back while the game is still gathering players.
/// </summary>
[NamedCommand("liarspokerquit", Aliases = ["liarspokerleave", "lpq"])]
public class QuitLiarsPokerCommand : QuitGameCommand<ILiarsPokerGame>
{
    protected override string ResourcePrefix => "liarspoker";
}
