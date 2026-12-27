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

public record PickDto(int Element, int Position, bool IsCaptain, bool IsViceCaptain);

/// <summary>A substitution FPL made itself because a starter did not play.</summary>
public record AutomaticSubDto(int ElementIn, int ElementOut);

public record EntryHistoryDto(int Bank);

/// <summary>From entry/{id}/transfers/ : every transfer this season, with the price paid.</summary>
public record TransferDto(int ElementIn, int ElementInCost, int Event, DateTimeOffset Time);

/// <summary>From entry/{id}/history/ : the chips played this season.</summary>
public record HistoryDto(List<ChipDto> Chips);

public record ChipDto(string Name, int Event);

/// <summary>From bootstrap-static/ : every player, club and gameweek in the game.</summary>
public record BootstrapDto(List<PlayerDto> Elements, List<ClubDto> Teams, List<GameweekDto> Events);

public record PlayerDto(int Id, string WebName, int Team, int ElementType, int NowCost, int CostChangeStart);

public record ClubDto(int Id, string Name, string ShortName);

public record GameweekDto(int Id, DateTimeOffset DeadlineTime);

/// <summary>From fixtures/ : one match. Event is null while a postponed match has no gameweek.</summary>
public record FixtureDto(
    int? Event,
    DateTimeOffset? KickoffTime,
    int TeamH,
    int TeamA,
    int TeamHDifficulty,
    int TeamADifficulty);
