using ElsaMina.Commands.TeamBuilding.Data;
using ElsaMina.Core.Services.Teams;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// Draws a team until the server accepts one: it knows the current bans, the exported data may not. The win predictor
/// does not choose between teams: it was no better than a coin flip on players it had never seen (October 2026).
/// </summary>
public sealed class TeamBuilderService : ITeamBuilderService, IDisposable
{
    // The server allows 12 validations and battles every 3 minutes
    private const int MAX_VALIDATIONS = 3;

    private readonly ITeamGenerator _generator;
    private readonly ISetFinisher _setFinisher;
    private readonly IWinPredictor _winPredictor;
    private readonly ITeamBuilderResources _resources;
    private readonly ITeamLegalityChecker _legalityChecker;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public TeamBuilderService(ITeamGenerator generator, ISetFinisher setFinisher, IWinPredictor winPredictor,
        ITeamBuilderResources resources, ITeamLegalityChecker legalityChecker)
    {
        _generator = generator;
        _setFinisher = setFinisher;
        _winPredictor = winPredictor;
        _resources = resources;
        _legalityChecker = legalityChecker;
    }

    public async Task<BuiltTeam> BuildAsync(IReadOnlyList<TeamSlot> core,
        CancellationToken cancellationToken = default)
    {
        CheckCore(core);
        // The server has a single core: builds wait for each other
        await _oneAtATime.WaitAsync(cancellationToken);
        try
        {
            return await DrawLegalTeamAsync(core, cancellationToken);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public void Dispose() => _oneAtATime.Dispose();

    private async Task<BuiltTeam> DrawLegalTeamAsync(IReadOnlyList<TeamSlot> core,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < MAX_VALIDATIONS; i++)
        {
            var slots = _generator.Fill(core).Slots;
            var sets = slots.Select(_setFinisher.Finish).ToList();
            var isValid = await _legalityChecker.ValidateAsync(ShowdownTeamsUtils.PackTeam(sets),
                _resources.Data.Format, cancellationToken);
            if (isValid != false)
            {
                return new BuiltTeam(sets, _winPredictor.Estimate(slots), isValid == true);
            }
        }

        throw new TeamBuilderException("teambuilding_no_legal_team");
    }

    private void CheckCore(IReadOnlyList<TeamSlot> core)
    {
        var data = _resources.Data;
        foreach (var slot in core)
        {
            if (!data.Species.TryGetValue(slot.Species, out var species))
            {
                throw new TeamBuilderException("teambuilding_banned_pokemon", slot.Species, data.Format);
            }

            var illegal = FindIllegalValue(slot, species, data);
            if (illegal != null)
            {
                throw new TeamBuilderException("teambuilding_illegal_set", species.Name, illegal);
            }
        }

        if (core.Select(slot => data.Species[slot.Species].Number).Distinct().Count() < core.Count)
        {
            throw new TeamBuilderException("teambuilding_same_pokemon_twice");
        }
    }

    private static string FindIllegalValue(TeamSlot slot, SpeciesData species, TeamBuilderData data)
    {
        if (slot.Item != null && !data.Items.ContainsKey(slot.Item))
        {
            return slot.Item;
        }

        if (slot.Ability != null && !species.Abilities.ContainsKey(slot.Ability))
        {
            return slot.Ability;
        }

        return slot.Moves.Find(move => !species.AllMoves.Contains(move) || !data.Moves.ContainsKey(move));
    }
}
