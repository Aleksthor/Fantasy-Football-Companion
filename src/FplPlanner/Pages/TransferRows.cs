namespace FplPlanner.Pages;

/// <summary>One shortlisted player in the transfer panel, as text ready to draw.</summary>
/// <param name="NextPoints">The projected points in <paramref name="NextMatches"/> together.</param>
/// <param name="Note">What buying them does to the bank, or why they cannot be bought. Empty while nobody is being sold.</param>
/// <param name="IsWarning">Draws the note in red.</param>
/// <param name="CanClick">False when there is nobody to replace yet, or when the rules forbid this transfer.</param>
/// <param name="IsBlocked">Fades the row, because the rules forbid this transfer.</param>
public record TransferRow(
    int PlayerId,
    string Name,
    string Club,
    string Price,
    string NextPoints,
    string Note,
    bool IsWarning,
    bool CanClick,
    bool IsBlocked,
    IReadOnlyList<OpponentTag> NextMatches);

/// <summary>The shortlisted players of one position.</summary>
public record TransferSection(string Title, IReadOnlyList<TransferRow> Rows);

/// <summary>One suggested transfer in the box under the team, as text ready to draw.</summary>
/// <param name="Cost">Whether it is free or takes a points hit, and what is left in the bank.</param>
/// <param name="HasHit">Draws the cost in red.</param>
public record SuggestionRow(
    PlannedTransfer Transfer, string OutName, string InName, string Points, string Cost, bool HasHit, string Details);

/// <summary>A transfer already planned for the gameweek on screen.</summary>
public record PlannedTransferRow(PlannedTransfer Transfer, string OutName, string InName, string Prices)
{
    public string UndoText => $"Cancel this transfer and keep {OutName}";
}
