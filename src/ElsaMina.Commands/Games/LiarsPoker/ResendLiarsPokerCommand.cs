using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Sends the player their private page again.
/// </summary>
[NamedCommand("liarspokerresend", Aliases = ["liarspokerpage", "lpr"])]
public class ResendLiarsPokerCommand : ResendGameCommand<ILiarsPokerGame>
{
    protected override string ResourcePrefix => "liarspoker";
}
