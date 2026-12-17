using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.Tarot;

public interface ITarotGame : ILeavableCardGame, IResendableCardGame, ISubstitutableCardGame
{
    IReadOnlyList<TarotPlayer> Players { get; }
    int PlayerCount { get; }
    TarotPhase Phase { get; }
    TarotPlayer CurrentPlayer { get; }
    TarotPlayer Taker { get; }
    TarotBid HighestBid { get; }

    IReadOnlyList<TarotCard> Dog { get; }
    IReadOnlyList<TarotCard> PendingDiscards { get; }
    bool DogRevealed { get; }
    TarotCard CalledKing { get; }
    TarotPlayer Partner { get; }
    bool PartnerRevealed { get; }

    TarotTrick CurrentTrick { get; }
    TarotTrick LastTrick { get; }
    TarotPlayer LastTrickWinner { get; }
    TarotCard LastPlayedCard { get; }
    int TrickNumber { get; }
    int TotalTricks { get; }

    TarotScoreResult ScoreResult { get; }

    bool SlamAnnounced { get; }

    /// <summary>
    /// True while the taker is shown the warning asking them to confirm a slam announcement.
    /// </summary>
    bool IsConfirmingSlam { get; }

    IReadOnlyList<(TarotPlayer Player, int Tier)> DeclaredPoignees { get; }
    int GetDeclarablePoigneeTier(TarotPlayer player);
    bool CanDeclarePoignee(TarotPlayer player);
    bool CanAnnounceSlam(TarotPlayer player);

    IReadOnlyList<(TarotPlayer Player, TarotMisereType Type)> DeclaredMiseres { get; }
    IReadOnlyList<TarotMisereType> GetDeclarableMisereTypes(TarotPlayer player);
    bool CanDeclareMisere(TarotPlayer player);

    IReadOnlyList<string> Log { get; }

    Task BidAsync(IUser user, TarotBid bid);
    Task CallKingAsync(IUser user, TarotCard card);
    Task DiscardAsync(IUser user, IReadOnlyList<TarotCard> cards);
    Task PlayAsync(IUser user, TarotCard card);
    Task DeclarePoigneeAsync(IUser user);
    Task DeclareMisereAsync(IUser user);
    Task AnnounceSlamAsync(IUser user, bool confirmed);
    Task CancelSlamAsync(IUser user);
    Task<(bool Success, string MessageKey, object[] Args)> ForceRequestSubAsync(string targetPlayerId);
}
