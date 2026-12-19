using ElsaMina.Core.Contexts;

namespace ElsaMina.Core.Services.Commands;

public class CommandInvoker : ICommandInvoker
{
    private readonly IContextFactory _contextFactory;
    private readonly ICommandExecutor _commandExecutor;

    public CommandInvoker(IContextFactory contextFactory, ICommandExecutor commandExecutor)
    {
        _contextFactory = contextFactory;
        _commandExecutor = commandExecutor;
    }

    public async Task<bool> TryInvokeAsync(IContext context, string command, string target,
        CancellationToken cancellationToken = default)
    {
        var commandContext = _contextFactory.CreateCommandContext(context, command, target ?? string.Empty);
        if (commandContext == null || !_commandExecutor.CanExecute(command, commandContext))
        {
            return false;
        }

        await _commandExecutor.TryExecuteCommandAsync(command, commandContext, cancellationToken);
        return true;
    }
}
