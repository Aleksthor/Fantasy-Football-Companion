using System.Globalization;
using System.Text.Json.Serialization;

namespace FplPlanner;

// The shape of the JSON that FPL sends. Only the fields we use are listed;
// anything else in the JSON is ignored. FplClient maps snake_case names for us,
// so "player_first_name" in the JSON fills PlayerFirstName here.
// FPL stores all money in tenths: £7.5m is 75.

/// <summary>From entry/{id}/ : the FPL profile.</summary>
public record EntryDto(
    int Id,
    string Name,
    string PlayerFirstName,
    string PlayerLastName,
    int? CurrentEvent,
    int? SummaryOverallPoints,
    int? SummaryOverallRank);

/// <summary>From entry/{id}/event/{gw}/picks/ : the 15 players picked for one gameweek.</summary>
public record PicksDto(
    string? ActiveChip,
    List<PickDto> Picks,
    List<AutomaticSubDto> AutomaticSubs,
    EntryHistoryDto EntryHistory);

/// <summary>Multiplier is how many times the points count: 2 for the captain, and 0 for someone left on the bench.</summary>
public record PickDto(int Element, int Position, int Multiplier, bool IsCaptain, bool IsViceCaptain);

/// <summary>A substitution FPL made itself because a starter did not play.</summary>
public record AutomaticSubDto(int ElementIn, int ElementOut);

public record EntryHistoryDto(int Bank, int EventTransfersCost);

/// <summary>From entry/{id}/transfers/ : every transfer this season, with the price paid.</summary>
public record TransferDto(int ElementIn, int ElementInCost, int Event, DateTimeOffset Time);

/// <summary>From entry/{id}/history/ : every gameweek played this season, and the chips used.</summary>
public record HistoryDto(List<PlayedGameweekDto> Current, List<ChipDto> Chips);

public record PlayedGameweekDto(int Event, int EventTransfers);

public record ChipDto(string Name, int Event);

/// <summary>From bootstrap-static/ : every player, club and gameweek in the game.</summary>
public record BootstrapDto(List<PlayerDto> Elements, List<ClubDto> Teams, List<GameweekDto> Events);

/// <summary>
/// Id is only valid for one season, while Code follows the player from season to season.
/// CanSelect is false for players who have left the league. The "per 90" numbers are averages per
/// 90 minutes played. Their names are spelled out because the automatic mapping gets "_90" wrong.
/// </summary>
public record PlayerDto(
    int Id,
    int Code,
    string WebName,
    string FirstName,
    string SecondName,
    int Team,
    int ElementType,
    int NowCost,
    int CostChangeStart,
    bool CanSelect,
    int TotalPoints,
    int Minutes,
    [property: JsonPropertyName("saves_per_90")] double SavesPer90,
    [property: JsonPropertyName("defensive_contribution_per_90")] double DefensiveContributionPer90,
    [property: JsonPropertyName("expected_goals_per_90")] double ExpectedGoalsPer90,
    [property: JsonPropertyName("expected_assists_per_90")] double ExpectedAssistsPer90);

/// <summary>Like a player, a club keeps its Code from season to season, but not its Id.</summary>
public record ClubDto(int Id, int Code, string Name, string ShortName);

public record GameweekDto(int Id, DateTimeOffset DeadlineTime, int AverageEntryScore);

/// <summary>From event/{gw}/live/ : what every player did in one gameweek.</summary>
public record LiveDto(List<LivePlayerDto> Elements);

/// <summary>Explain has one item for each match the player's club played in the gameweek.</summary>
public record LivePlayerDto(int Id, LiveStatsDto Stats, List<LiveMatchDto> Explain);

public record LiveStatsDto(int TotalPoints, int Minutes);

public record LiveMatchDto(int Fixture);

/// <summary>From element-summary/{id}/ : one player's matches this season, and their totals from earlier seasons.</summary>
public record PlayerSummaryDto(List<PlayedMatchDto> History, List<PastSeasonDto> HistoryPast);

/// <summary>
/// One club match. The player gets 0 points for a match they did not play in. OpponentTeam is a club's Id.
/// FPL sends some of these numbers as text, such as "0.12", and leaves out stats it does not keep.
/// </summary>
[JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
public record PlayedMatchDto(
    int Fixture,
    DateTimeOffset KickoffTime,
    int OpponentTeam,
    bool WasHome,
    double? TotalPoints,
    double? Minutes,
    double? Starts,
    double? GoalsScored,
    double? Assists,
    double? CleanSheets,
    double? GoalsConceded,
    double? Saves,
    double? Bonus,
    double? Bps,
    double? DefensiveContribution,
    double? IctIndex,
    double? YellowCards,
    double? ExpectedGoals,
    double? ExpectedAssists,
    double? ExpectedGoalsConceded);

/// <summary>SeasonName is written like "2025/26".</summary>
public record PastSeasonDto(string SeasonName, int TotalPoints, int Minutes)
{
    public int StartYear => int.Parse(SeasonName.AsSpan(0, 4), CultureInfo.InvariantCulture);
}

/// <summary>
/// From fixtures/ : one match. Event is null while a postponed match has no gameweek.
/// The scores are null until kick-off. FinishedProvisional turns true at full time, a while before FPL confirms the bonus points.
/// </summary>
public record FixtureDto(
    int Id,
    int? Event,
    bool FinishedProvisional,
    DateTimeOffset? KickoffTime,
    int TeamH,
    int TeamA,
    int? TeamHScore,
    int? TeamAScore,
    int TeamHDifficulty,
    int TeamADifficulty);
