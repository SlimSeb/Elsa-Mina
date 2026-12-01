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
    void OnBattleEnded();

    /// <summary>
    /// What the server's last updatesearch says: whether the bot is searching for a battle, and whether it plays one.
    /// </summary>
    void OnSearchStateUpdated(bool isSearching, bool isInGame);
}
