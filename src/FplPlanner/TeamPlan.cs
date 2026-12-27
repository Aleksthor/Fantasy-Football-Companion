using System.Text.Json.Serialization;

namespace FplPlanner;

public enum PlayerPosition
{
    // The numbers are FPL's own element_type values.
    Goalkeeper = 1,
    Defender = 2,
    Midfielder = 3,
    Forward = 4,
}

/// <summary>One player. Prices are in millions.</summary>
public record SquadPlayer(
    int Id,
    string Name,
    int ClubId,
    string Club,
    PlayerPosition Position,
    decimal Price,
    decimal SellingPrice);

/// <summary>
/// The 15 players in FPL's order: 0-10 start, 11 is the reserve goalkeeper,
/// and 12-14 are the outfield substitutes, first choice first.
/// </summary>
public record Lineup(List<int> PlayerIds, int CaptainId, int ViceCaptainId)
{
    public const int StarterCount = 11;

    // Worked out from PlayerIds, so there is no need to save these two.
    [JsonIgnore]
    public IEnumerable<int> Starters => PlayerIds.Take(StarterCount);

    [JsonIgnore]
    public IEnumerable<int> Bench => PlayerIds.Skip(StarterCount);

    public bool IsStarter(int playerId) => PlayerIds.IndexOf(playerId) is >= 0 and < StarterCount;

    /// <summary>Returns a copy where the two players have traded places.</summary>
    public Lineup Swap(int playerA, int playerB)
    {
        List<int> ids = PlayerIds
            .Select(id => id == playerA ? playerB : id == playerB ? playerA : id)
            .ToList();
        var swapped = this with { PlayerIds = ids };

        // A player who goes to the bench hands the armband to the one coming on.
        return IsStarter(playerA) == IsStarter(playerB)
            ? swapped
            : swapped with
            {
                CaptainId = Other(CaptainId),
                ViceCaptainId = Other(ViceCaptainId),
            };

        int Other(int id) => id == playerA ? playerB : id == playerB ? playerA : id;
    }
}

/// <summary>
/// The squad's line-up for every gameweek, now and planned. It knows the FPL rules
/// but nothing about the window, the internet or files.
/// </summary>
public class TeamPlan
{
    private readonly IReadOnlyDictionary<int, SquadPlayer> _players;
    private readonly Lineup _currentLineup;
    private readonly Lineup _startingPoint;
    private readonly SortedDictionary<int, Lineup> _changes = [];

    /// <param name="players">Every player in the game, by ID.</param>
    /// <param name="currentGameweek">The latest gameweek whose deadline has passed.</param>
    /// <param name="currentLineup">The team that played it.</param>
    /// <param name="startingPoint">
    /// The team that carries on into the next gameweek. It only differs from
    /// <paramref name="currentLineup"/> after a Free Hit or automatic substitutions.
    /// </param>
    /// <param name="bank">Money not spent on players, in millions.</param>
    public TeamPlan(
        IReadOnlyDictionary<int, SquadPlayer> players,
        int currentGameweek,
        int lastGameweek,
        Lineup currentLineup,
        Lineup startingPoint,
        decimal bank)
    {
        _players = players;
        CurrentGameweek = currentGameweek;
        LastGameweek = lastGameweek;
        _currentLineup = currentLineup;
        _startingPoint = startingPoint;
        Bank = bank;
    }

    public int CurrentGameweek { get; }
    public int LastGameweek { get; }
    public decimal Bank { get; }

    /// <summary>What the squad costs today plus the bank. This is the "team value" FPL shows.</summary>
    public decimal TeamValue => _startingPoint.PlayerIds.Sum(id => _players[id].Price) + Bank;

    /// <summary>What we could spend if we sold everyone. FPL keeps half of any profit on a player.</summary>
    public decimal SellingValue => _startingPoint.PlayerIds.Sum(id => _players[id].SellingPrice) + Bank;

    /// <summary>The gameweeks the user has changed, for saving to a file.</summary>
    public IReadOnlyDictionary<int, Lineup> Changes => _changes;

    public SquadPlayer GetPlayer(int playerId) => _players[playerId];

    /// <summary>A gameweek can be planned until its deadline has passed.</summary>
    public bool IsLocked(int gameweek) => gameweek <= CurrentGameweek;

    public bool HasChanges(int gameweek) => _changes.ContainsKey(gameweek);

    /// <summary>
    /// The line-up for a gameweek. Changes carry forward, as they do in FPL: without its own
    /// changes, a gameweek looks like the closest changed gameweek before it.
    /// </summary>
    public Lineup GetLineup(int gameweek)
    {
        if (IsLocked(gameweek))
        {
            return _currentLineup;
        }

        return _changes.LastOrDefault(change => change.Key <= gameweek).Value ?? _startingPoint;
    }

    /// <summary>True if the two players may trade places without breaking the FPL rules.</summary>
    public bool CanSwap(int gameweek, int playerA, int playerB)
    {
        Lineup lineup = GetLineup(gameweek);

        // Two starters trading places would change nothing.
        return !IsLocked(gameweek)
            && playerA != playerB
            && !(lineup.IsStarter(playerA) && lineup.IsStarter(playerB))
            && IsLegal(lineup.Swap(playerA, playerB));
    }

    public void Swap(int gameweek, int playerA, int playerB)
    {
        if (!CanSwap(gameweek, playerA, playerB))
        {
            throw new InvalidOperationException("These two players cannot trade places.");
        }

        _changes[gameweek] = GetLineup(gameweek).Swap(playerA, playerB);
    }

    /// <summary>Forgets the changes made in this gameweek.</summary>
    public void Reset(int gameweek) => _changes.Remove(gameweek);

    /// <summary>
    /// Brings back changes from a file. If real transfers have been made since then,
    /// each new player takes the planned place of the player they replaced.
    /// </summary>
    public void Restore(IReadOnlyDictionary<int, Lineup> savedChanges)
    {
        foreach ((int gameweek, Lineup saved) in savedChanges)
        {
            if (!IsLocked(gameweek) && gameweek <= LastGameweek && FitToSquad(saved) is Lineup lineup)
            {
                _changes[gameweek] = lineup;
            }
        }
    }

    // Returns null if the saved line-up cannot be made to fit, for example after the file was edited by hand.
    private Lineup? FitToSquad(Lineup saved)
    {
        if (saved.PlayerIds is null || saved.PlayerIds.Distinct().Count() != _startingPoint.PlayerIds.Count)
        {
            return null;
        }

        var arrivals = _startingPoint.PlayerIds.Except(saved.PlayerIds).ToList();
        var departures = saved.PlayerIds.Except(_startingPoint.PlayerIds).ToList();
        if (arrivals.Count != departures.Count)
        {
            return null;
        }

        Lineup result = saved;
        foreach (int departed in departures)
        {
            // Transfers are always like for like: a sold defender is replaced by a defender.
            if (!_players.TryGetValue(departed, out SquadPlayer? old))
            {
                return null;
            }

            int arrived = arrivals.Find(id => _players[id].Position == old.Position);
            if (arrived == 0)
            {
                return null;
            }

            arrivals.Remove(arrived);
            result = new Lineup(
                result.PlayerIds.Select(id => id == departed ? arrived : id).ToList(),
                result.CaptainId == departed ? arrived : result.CaptainId,
                result.ViceCaptainId == departed ? arrived : result.ViceCaptainId);
        }

        return IsLegal(result) ? result : null;
    }

    // One goalkeeper in each goalkeeper place, and at least 3 defenders, 2 midfielders and 1 forward.
    private bool IsLegal(Lineup lineup)
    {
        PlayerPosition PositionAt(int index) => _players[lineup.PlayerIds[index]].Position;
        int Starting(PlayerPosition position) => lineup.Starters.Count(id => _players[id].Position == position);

        return PositionAt(0) == PlayerPosition.Goalkeeper
            && PositionAt(Lineup.StarterCount) == PlayerPosition.Goalkeeper
            && Starting(PlayerPosition.Goalkeeper) == 1
            && Starting(PlayerPosition.Defender) >= 3
            && Starting(PlayerPosition.Midfielder) >= 2
            && Starting(PlayerPosition.Forward) >= 1;
    }
}
