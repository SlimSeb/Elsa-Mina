namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// A value drawn for a hidden field, not written yet. A null token means that no value is legal there.
/// </summary>
/// <param name="LogProbability">The value's, at temperature 1.</param>
/// <param name="Confidence">How sure the network is of the field: the surest are written first.</param>
public sealed record FieldDraw(
    int Pokemon,
    int Slot,
    TeamField Field,
    int? Token,
    double LogProbability,
    double Confidence);
