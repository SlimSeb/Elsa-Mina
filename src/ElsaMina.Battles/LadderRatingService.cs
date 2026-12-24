using ElsaMina.Battles.Telemetry;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.UserData;

namespace ElsaMina.Battles;

public class LadderRatingService : ILadderRatingService
{
    private readonly IUserDataService _userDataService;
    private readonly IConfiguration _configuration;
    private readonly IBattleTelemetryService _telemetryService;

    public LadderRatingService(IUserDataService userDataService, IConfiguration configuration,
        IBattleTelemetryService telemetryService)
    {
        _userDataService = userDataService;
        _configuration = configuration;
        _telemetryService = telemetryService;
    }

    public async Task<IReadOnlyDictionary<string, UserDataRankingDto>> GetRatingsAsync(
        CancellationToken cancellationToken = default)
    {
        var userData = await _userDataService.GetLatestUserDataAsync(_configuration.Name, cancellationToken);
        if (userData == null)
        {
            return null;
        }

        if (userData.Ratings == null)
        {
            return new Dictionary<string, UserDataRankingDto>();
        }

        foreach (var (format, rating) in userData.Ratings)
        {
            _telemetryService.RecordLadderRating(format, rating.Elo, rating.Gxe);
        }

        return new Dictionary<string, UserDataRankingDto>(userData.Ratings);
    }
}
