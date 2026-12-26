using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

public sealed class LiarsPokerPlayer : ISubstitutablePlayer
{
    public LiarsPokerPlayer(IUser user)
    {
        User = user;
    }

    public IUser User { get; private set; }
    public string UserId => User.UserId;
    public string Name => User.Name;

    public bool WantsSub { get; set; }

    /// <summary>
    /// One point per lost round. Reaching the limit of the game eliminates the player.
    /// </summary>
    public int Points { get; set; }

    public bool IsEliminated { get; set; }

    public void SubstituteWith(IUser user)
    {
        User = user;
        WantsSub = false;
    }
}
