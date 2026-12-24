using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Telemetry;
using ElsaMina.Core.Services.Clock;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Utils;

namespace ElsaMina.Battles.Results;

public class BattleResultsService : IBattleResultsService
{
    private readonly IBattleDecisionManager _battleDecisionManager;
    private readonly IClockService _clockService;
    private readonly IConfiguration _configuration;
    private readonly IBattleTelemetryService _telemetryService;
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Format, BattleDecisionStrategy Strategy), BattleRecord> _records = [];
    private BattleResult _lastResult;

    public BattleResultsService(IBattleDecisionManager battleDecisionManager, IClockService clockService,
        IConfiguration configuration, IBattleTelemetryService telemetryService)
    {
        _battleDecisionManager = battleDecisionManager;
        _clockService = clockService;
        _configuration = configuration;
        _telemetryService = telemetryService;
    }

    public BattleResult LastResult
    {
        get
        {
            lock (_lock)
            {
                return _lastResult;
            }
        }
    }

    public BattleOutcome? GetOutcome(BattleMessageResult result)
    {
        if (result.IsTie)
        {
            return BattleOutcome.Tied;
        }

        if (string.IsNullOrWhiteSpace(result.WinnerName))
        {
            return null;
        }

        return result.WinnerName.ToLowerAlphaNum() == _configuration.Name.ToLowerAlphaNum()
            ? BattleOutcome.Won
            : BattleOutcome.Lost;
    }

    public void OnBattleStarted(BattleContext context)
    {
        context.Strategy ??= _battleDecisionManager.ActiveStrategy;
    }

    public void OnBattleEnded(BattleContext context, BattleOutcome outcome)
    {
        var strategy = context.Strategy ?? _battleDecisionManager.ActiveStrategy;
        var result = new BattleResult(context.RoomId, context.Format, strategy, outcome, context.Tracked.Turn,
            _clockService.CurrentUtcDateTimeOffset);
        lock (_lock)
        {
            var key = (result.Format, strategy);
            var record = _records.GetValueOrDefault(key) ?? new BattleRecord(result.Format, strategy, 0, 0, 0);
            _records[key] = record.Add(outcome);
            _lastResult = result;
        }

        _telemetryService.RecordBattleEnded(result.Format, strategy, outcome);
    }

    public IReadOnlyList<BattleRecord> GetRecords()
    {
        lock (_lock)
        {
            return _records.Values.OrderByDescending(record => record.Played).ToList();
        }
    }
}
