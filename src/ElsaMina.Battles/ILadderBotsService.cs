namespace ElsaMina.Battles;

/// <summary>
/// The bot account's "allow ladder bots" setting: whether the ladder may match it with accounts Showdown knows are
/// bots. Accounts running a bot without being registered as one are matched either way.
/// </summary>
public interface ILadderBotsService
{
    /// <summary>
    /// The setting as the server last sent it (|updateuser|), null before it did.
    /// </summary>
    bool? AreBotsAllowed { get; }

    /// <summary>
    /// Asks the server to change the setting (/allowbots or /blockbots); it confirms with an |updateuser|.
    /// </summary>
    void SetBotsAllowed(bool allowed);

    void OnSettingReceived(bool allowed);
}
