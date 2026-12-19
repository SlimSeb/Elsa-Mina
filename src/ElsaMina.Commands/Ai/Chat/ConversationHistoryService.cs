using System.Reflection;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Ai.Chat;

public sealed class ConversationHistoryService : IConversationHistoryService
{
    private const int MAX_HISTORY_MESSAGES = 20;

    // Questions asked to the bot stay in the history, without the command, so that a follow-up ("and in that
    // gen?") can refer to them. Other commands are left out.
    private static readonly HashSet<string> ASK_COMMAND_NAMES = ReadCommandNames(typeof(AskElsaCommand));

    private readonly IConfiguration _configuration;

    public ConversationHistoryService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public List<LanguageModelMessage> BuildConversation(IRoom room, IUser sender, string latestMessage)
    {
        var botId = _configuration.Name.ToLowerAlphaNum();
        var currentQuestion = latestMessage?.Trim() ?? string.Empty;
        var isCurrentQuestionSkipped = currentQuestion.Length == 0;
        var conversation = new List<LanguageModelMessage>();

        // Newest first
        foreach (var (user, message) in room.LastMessages)
        {
            var (text, isQuestion) = ReadMessage(message);
            if (text == null)
            {
                continue;
            }

            var userId = user.ToLowerAlphaNum();

            // The question being answered may already be recorded: it is added last, below, either way
            if (!isCurrentQuestionSkipped && isQuestion && userId == sender.UserId && text == currentQuestion)
            {
                isCurrentQuestionSkipped = true;
                continue;
            }

            var role = userId == botId ? MessageRole.Agent : MessageRole.User;
            conversation.Add(new LanguageModelMessage
            {
                Role = role,
                Content = role == MessageRole.User ? $"{FormatUserName(user)}: {text}" : text
            });
        }

        conversation.Reverse();
        if (currentQuestion.Length > 0)
        {
            conversation.Add(new LanguageModelMessage
            {
                Role = MessageRole.User,
                Content = $"{FormatUserName(sender.Name)}: {currentQuestion}"
            });
        }

        TrimHistory(conversation);
        return conversation;
    }

    private static HashSet<string> ReadCommandNames(Type commandType)
    {
        var attribute = commandType.GetCustomAttribute<NamedCommandAttribute>();
        return attribute == null
            ? []
            : new HashSet<string>([attribute.Name, ..attribute.Aliases], StringComparer.OrdinalIgnoreCase);
    }

    private static void TrimHistory(List<LanguageModelMessage> history)
    {
        if (history.Count <= MAX_HISTORY_MESSAGES)
        {
            return;
        }

        var removeCount = history.Count - MAX_HISTORY_MESSAGES;
        history.RemoveRange(0, removeCount);
    }

    private static string FormatUserName(string user)
    {
        if (string.IsNullOrEmpty(user))
        {
            return user;
        }

        return user.Length > 1 && !char.IsLetterOrDigit(user[0]) ? user[1..] : user;
    }

    /// <summary>
    /// What a chat message adds to the conversation: its text, the question alone for a question asked to the bot,
    /// or null for an empty message or another command.
    /// </summary>
    private (string Text, bool IsQuestion) ReadMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return (null, false);
        }

        var trigger = _configuration.Trigger ?? string.Empty;
        if (trigger.Length == 0 || !message.StartsWith(trigger, StringComparison.OrdinalIgnoreCase))
        {
            return (message, false);
        }

        // Parsed as commands are: the command name up to the first space, its target after
        var command = message[trigger.Length..];
        var spaceIndex = command.IndexOf(' ');
        if (spaceIndex <= 0 || !ASK_COMMAND_NAMES.Contains(command[..spaceIndex]))
        {
            return (null, false);
        }

        var question = command[(spaceIndex + 1)..].Trim();
        return question.Length > 0 ? (question, true) : (null, false);
    }
}
