namespace FplPlanner;

/// <summary>
/// The rate to expect from a player who has never played a season in FPL. It comes from the price FPL gave them
/// when they were added to the game. FPL sets that price by judging how well the player will do, and in past
/// seasons it predicted new players better than the stats from their previous club did.
/// </summary>
public static class NewPlayerRate
{
    // What new players scored per club match, by starting price in millions. Missed matches count as 0.
    // Worked out from about 1,600 players who were new to FPL between 2018/19 and 2025/26. Few new players
    // are expensive, so those rates also lean on what other players at the same price scored.
    // The prices must go from low to high.
    private static readonly Dictionary<PlayerPosition, (double Price, double Rate)[]> Rates = new()
    {
        [PlayerPosition.Goalkeeper] = [(4.0, 0.07), (4.5, 1.05), (5.0, 2.28), (5.5, 3.20)],
        [PlayerPosition.Defender] = [(4.0, 0.23), (4.5, 1.27), (5.0, 1.55), (5.5, 1.87), (6.0, 2.63)],
        [PlayerPosition.Midfielder] = [(4.5, 0.21), (5.0, 1.22), (5.5, 1.45), (6.0, 1.94), (7.0, 2.19), (8.0, 3.69)],
        [PlayerPosition.Forward] = [(4.5, 0.16), (5.0, 0.89), (5.5, 1.33), (6.0, 1.91), (7.0, 2.19), (8.0, 3.23)],
    };

    /// <summary>The FPL points to expect per club match, or null for a position that isn't in the table.</summary>
    /// <param name="position">The player's position in FPL.</param>
    /// <param name="startPrice">The price in millions when FPL added the player, not the price now.</param>
    public static double? GetPointsPerMatch(PlayerPosition position, decimal startPrice)
    {
        if (!Rates.TryGetValue(position, out (double Price, double Rate)[]? points))
        {
            return null;
        }

        double price = (double)startPrice;
        if (price <= points[0].Price)
        {
            return points[0].Rate;
        }

        for (int i = 1; i < points.Length; i++)
        {
            (double Price, double Rate) low = points[i - 1];
            (double Price, double Rate) high = points[i];
            if (price <= high.Price)
            {
                return double.Lerp(low.Rate, high.Rate, (price - low.Price) / (high.Price - low.Price));
            }
        }

        return points[^1].Rate;
    }
}
