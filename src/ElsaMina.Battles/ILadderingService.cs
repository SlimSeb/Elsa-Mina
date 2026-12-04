namespace ElsaMina.Battles;

public interface ILadderingService
{
    bool IsLaddering { get; }
    string Format { get; }
    LadderingStatus Status { get; }
    void Start(string format);

    /// <summary>
    /// Ladders in a format until the bot's Elo there, rounded as the ladder shows it, reaches a target: the rating is
    /// checked before each search, and once it reaches the target laddering stops and <paramref name="onTargetReached"/>
    /// is called with it.
    /// </summary>
    void StartUntil(string format, int targetElo, Action<int> onTargetReached);
    void Stop();
    /// <summary>
    /// One of the bot's battles (<paramref name="roomId"/>) ended: searches the next one, unless the server's last
    /// updatesearch already shows a search or another game.
    /// </summary>
    void OnBattleEnded(string roomId);

    /// <summary>
    /// What the server's last updatesearch says: whether the bot is searching for a battle, and the rooms of the games
    /// it plays.
    /// </summary>
    void OnSearchStateUpdated(bool isSearching, IReadOnlyCollection<string> gameRoomIds);
}
