namespace FplPlanner;

// Part 1: the shape of the JSON that FPL sends. Only the fields we use are listed;
// anything else in the JSON is ignored. FplClient maps snake_case names for us,
// so "player_first_name" in the JSON fills PlayerFirstName here.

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
public record PicksDto(string? ActiveChip, List<PickDto> Picks);

public record PickDto(int Element, int Position, bool IsCaptain, bool IsViceCaptain);

/// <summary>From bootstrap-static/ : every player and club in the game.</summary>
public record BootstrapDto(List<PlayerDto> Elements, List<ClubDto> Teams);

public record PlayerDto(int Id, string WebName, int Team, int ElementType, int NowCost);

public record ClubDto(int Id, string ShortName);

// Part 2: the tidy version that the window displays.

public enum PlayerPosition
{
    // The numbers are FPL's own element_type values.
    Goalkeeper = 1,
    Defender = 2,
    Midfielder = 3,
    Forward = 4,
}

/// <summary>One player card in the window.</summary>
public record SquadPlayer(string Name, string Club, PlayerPosition Position, decimal Price, string Badge);

public record Squad(int Gameweek, string? ActiveChip, List<SquadPlayer> Starters, List<SquadPlayer> Bench)
{
    public IEnumerable<SquadPlayer> Goalkeepers => InPosition(PlayerPosition.Goalkeeper);
    public IEnumerable<SquadPlayer> Defenders => InPosition(PlayerPosition.Defender);
    public IEnumerable<SquadPlayer> Midfielders => InPosition(PlayerPosition.Midfielder);
    public IEnumerable<SquadPlayer> Forwards => InPosition(PlayerPosition.Forward);

    private IEnumerable<SquadPlayer> InPosition(PlayerPosition position) =>
        Starters.Where(player => player.Position == position);
}
