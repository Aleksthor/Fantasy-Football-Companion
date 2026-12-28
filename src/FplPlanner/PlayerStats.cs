namespace FplPlanner;

/// <summary>One player's season so far. Prices are in millions, and StartPrice is from when FPL added the player. Id is only valid for one season.</summary>
public record PlayerStats(
    int Id,
    int Code,
    string Name,
    string FullName,
    int ClubId,
    string Club,
    string ClubName,
    PlayerPosition Position,
    bool CanBuy,
    decimal Price,
    decimal StartPrice,
    int Points,
    int Minutes,
    double SavesPer90,
    double DefconPer90,
    double ExpectedGoalsPer90,
    double ExpectedAssistsPer90) : IFormPlayer;

public static class PlayerStatsExtensions
{
    /// <summary>Most points first. On a tie, the most expensive player first.</summary>
    public static IEnumerable<PlayerStats> BestFirst(this IEnumerable<PlayerStats> players) => players
        .OrderByDescending(player => player.Points)
        .ThenByDescending(player => player.Price)
        .ThenBy(player => player.Name);
}
