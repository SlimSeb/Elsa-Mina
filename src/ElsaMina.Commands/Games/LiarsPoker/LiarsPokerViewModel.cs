using ElsaMina.Core.Services.Templates;

namespace ElsaMina.Commands.Games.LiarsPoker;

public class LiarsPokerViewModel : LocalizableViewModel
{
    public string BotName { get; init; }
    public string Trigger { get; init; }
    public string RoomId { get; init; }
    public ILiarsPokerGame Game { get; init; }

    /// <summary>
    /// The player the private page is rendered for. <c>null</c> for the public panels.
    /// </summary>
    public LiarsPokerPlayer Viewer { get; init; }
}
