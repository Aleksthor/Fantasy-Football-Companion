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

/// <summary>
/// One player. Prices are in millions, and StartPrice is from when FPL added the player. Code is the number the shortlist remembers players by.
/// CanBuy is false for players who have left the league.
/// </summary>
public record SquadPlayer(
    int Id,
    int Code,
    string Name,
    int ClubId,
    string Club,
    PlayerPosition Position,
    decimal Price,
    decimal StartPrice,
    decimal SellingPrice,
    int Points,
    int Minutes,
    bool CanBuy) : IFormPlayer;

/// <summary>One planned transfer: who leaves and who arrives.</summary>
public record PlannedTransfer(int OutId, int InId);

/// <summary>Why a player cannot be bought. Money is not on this list: see <see cref="TeamPlan.GetBankAfter"/>.</summary>
public enum TransferProblem
{
    None,
    NotAllowed,
    AlreadyOwned,
    LeftTheLeague,
    TooManyFromClub,
}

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

    /// <summary>Returns a copy where a new player has taken over someone's place, and their armband if they had one.</summary>
    public Lineup Replace(int outId, int inId) => new(
        PlayerIds.Select(id => id == outId ? inId : id).ToList(),
        CaptainId == outId ? inId : CaptainId,
        ViceCaptainId == outId ? inId : ViceCaptainId);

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
/// The squad's line-up and transfers for every gameweek, now and planned. It knows the FPL rules
/// but nothing about the window, the internet or files.
/// </summary>
public class TeamPlan
{
    public const int MaxFreeTransfers = 5;
    public const int PointsPerExtraTransfer = 4;
    public const int MaxPlayersPerClub = 3;

    private readonly IReadOnlyDictionary<int, SquadPlayer> _players;
    private readonly Lineup _currentLineup;
    private readonly Lineup _startingPoint;
    private readonly decimal _startingBank;
    private readonly int _startingFreeTransfers;

    // A gameweek with transfers always has a line-up in _changes too.
    private readonly SortedDictionary<int, Lineup> _changes = [];
    private readonly SortedDictionary<int, List<PlannedTransfer>> _transfers = [];

    /// <param name="players">Every player in the game, by ID.</param>
    /// <param name="currentGameweek">The latest gameweek whose deadline has passed.</param>
    /// <param name="currentLineup">The team that played it.</param>
    /// <param name="startingPoint">
    /// The team that carries on into the next gameweek. It only differs from
    /// <paramref name="currentLineup"/> after a Free Hit or automatic substitutions.
    /// </param>
    /// <param name="bank">Money not spent on players, in millions.</param>
    /// <param name="freeTransfers">Free transfers available for the next gameweek.</param>
    public TeamPlan(
        IReadOnlyDictionary<int, SquadPlayer> players,
        int currentGameweek,
        int lastGameweek,
        Lineup currentLineup,
        Lineup startingPoint,
        decimal bank,
        int freeTransfers)
    {
        _players = players;
        CurrentGameweek = currentGameweek;
        LastGameweek = lastGameweek;
        _currentLineup = currentLineup;
        _startingPoint = startingPoint;
        _startingBank = bank;
        _startingFreeTransfers = freeTransfers;
    }

    /// <summary>A second plan that starts out the same, for trying something without touching this one.</summary>
    public TeamPlan Copy()
    {
        var copy = new TeamPlan(
            _players, CurrentGameweek, LastGameweek, _currentLineup, _startingPoint, _startingBank, _startingFreeTransfers);

        // The line-ups and transfer lists are always replaced and never edited, so both plans can share them.
        foreach ((int gameweek, Lineup lineup) in _changes)
        {
            copy._changes[gameweek] = lineup;
        }

        foreach ((int gameweek, List<PlannedTransfer> transfers) in _transfers)
        {
            copy._transfers[gameweek] = transfers;
        }

        return copy;
    }

    public int CurrentGameweek { get; }
    public int LastGameweek { get; }

    /// <summary>The gameweeks the user has changed, for saving to a file.</summary>
    public IReadOnlyDictionary<int, Lineup> Changes => _changes;

    /// <summary>All planned transfers by gameweek, for saving to a file.</summary>
    public IReadOnlyDictionary<int, List<PlannedTransfer>> Transfers => _transfers;

    /// <summary>Every player in the game.</summary>
    public IEnumerable<SquadPlayer> AllPlayers => _players.Values;

    /// <summary>
    /// Money left after this gameweek's transfers, at today's prices. Below zero means the plan costs too much.
    /// </summary>
    public decimal GetBank(int gameweek) => GetSquad(gameweek).Bank;

    /// <summary>What the squad costs today plus the bank. This is the "team value" FPL shows.</summary>
    public decimal GetTeamValue(int gameweek)
    {
        Squad squad = GetSquad(gameweek);
        return squad.SellingPrices.Keys.Sum(id => _players[id].Price) + squad.Bank;
    }

    /// <summary>What we could spend if we sold everyone. FPL keeps half of any profit on a player.</summary>
    public decimal GetSellingValue(int gameweek)
    {
        Squad squad = GetSquad(gameweek);
        return squad.SellingPrices.Values.Sum() + squad.Bank;
    }

    /// <summary>The players we own in this gameweek, with what we would get for each.</summary>
    public IReadOnlyDictionary<int, decimal> GetOwnedPlayers(int gameweek) => GetSquad(gameweek).SellingPrices;

    /// <summary>What we get for a player we own in this gameweek.</summary>
    public decimal GetSellingPrice(int gameweek, int playerId) => GetSquad(gameweek).SellingPrices[playerId];

    public SquadPlayer GetPlayer(int playerId) => _players[playerId];

    /// <summary>Like <see cref="GetPlayer"/>, but returns null if FPL has no player with this ID.</summary>
    public SquadPlayer? FindPlayer(int playerId) => _players.GetValueOrDefault(playerId);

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

    public IReadOnlyList<PlannedTransfer> GetTransfers(int gameweek) => _transfers.GetValueOrDefault(gameweek) ?? [];

    /// <summary>
    /// How many free transfers this gameweek starts with. Unused ones are saved, up to five,
    /// and each new gameweek adds one.
    /// </summary>
    public int GetFreeTransfers(int gameweek)
    {
        int free = _startingFreeTransfers;
        for (int earlier = CurrentGameweek + 1; earlier < gameweek; earlier++)
        {
            free = NextFreeTransfers(free, GetTransfers(earlier).Count);
        }

        return free;
    }

    /// <summary>The points FPL takes away for transfers beyond the free ones, known as a "hit".</summary>
    public int GetHit(int gameweek) =>
        Math.Max(0, GetTransfers(gameweek).Count - GetFreeTransfers(gameweek)) * PointsPerExtraTransfer;

    /// <summary>The points hits of all planned gameweeks together.</summary>
    public int GetTotalHit() => _transfers.Keys.Sum(GetHit);

    /// <summary>The free transfers left for the gameweek after one that used this many.</summary>
    public static int NextFreeTransfers(int free, int used) => Math.Min(MaxFreeTransfers, Math.Max(0, free - used) + 1);

    /// <summary>The first gameweek where the plan costs more than we have, or null if we can afford it all.</summary>
    public int? FindFirstOverBudget()
    {
        foreach (int gameweek in _transfers.Keys)
        {
            if (GetBank(gameweek) < 0)
            {
                return gameweek;
            }
        }

        return null;
    }

    /// <summary>Checks every rule except money, which <see cref="GetBankAfter"/> answers.</summary>
    public TransferProblem GetTransferProblem(int gameweek, int outId, int inId)
    {
        Dictionary<int, decimal> owned = GetSquad(gameweek).SellingPrices;
        SquadPlayer arriving = _players[inId];

        if (IsLocked(gameweek) || !owned.ContainsKey(outId) || _players[outId].Position != arriving.Position)
        {
            return TransferProblem.NotAllowed;
        }

        if (owned.ContainsKey(inId))
        {
            return TransferProblem.AlreadyOwned;
        }

        if (!arriving.CanBuy)
        {
            return TransferProblem.LeftTheLeague;
        }

        int clubmates = owned.Keys.Count(id => id != outId && _players[id].ClubId == arriving.ClubId);
        return clubmates >= MaxPlayersPerClub ? TransferProblem.TooManyFromClub : TransferProblem.None;
    }

    /// <summary>What would be in the bank after one more transfer. Below zero means we cannot afford it.</summary>
    public decimal GetBankAfter(int gameweek, int outId, int inId)
    {
        Squad before = GetSquad(gameweek - 1);
        return Apply(before, Combine(GetTransfers(gameweek), new PlannedTransfer(outId, inId))).Bank;
    }

    /// <summary>
    /// Plans a transfer. The new player takes over the old one's place from this gameweek on.
    /// Going over budget is allowed, because a later sale may pay for it.
    /// </summary>
    /// <returns>Transfers that no longer fit after this one, and were removed.</returns>
    public IReadOnlyList<PlannedTransfer> Transfer(int gameweek, int outId, int inId)
    {
        if (GetTransferProblem(gameweek, outId, inId) != TransferProblem.None)
        {
            throw new InvalidOperationException("This transfer breaks the FPL rules.");
        }

        SetTransfers(gameweek, Combine(GetTransfers(gameweek), new PlannedTransfer(outId, inId)));
        _changes[gameweek] = GetLineup(gameweek).Replace(outId, inId);
        ReplaceInLaterChanges(gameweek, outId, inId);
        return Repair(gameweek);
    }

    /// <summary>Cancels one planned transfer, so the player who was leaving stays.</summary>
    /// <returns>Other transfers that no longer fit, and were removed too.</returns>
    public IReadOnlyList<PlannedTransfer> UndoTransfer(int gameweek, PlannedTransfer transfer)
    {
        SetTransfers(gameweek, GetTransfers(gameweek).Where(item => item != transfer).ToList());
        _changes[gameweek] = GetLineup(gameweek).Replace(transfer.InId, transfer.OutId);
        ReplaceInLaterChanges(gameweek, transfer.InId, transfer.OutId);
        return Repair(gameweek);
    }

    /// <summary>Forgets the substitutions and transfers made in this gameweek.</summary>
    /// <returns>Later transfers that no longer fit, and were removed too.</returns>
    public IReadOnlyList<PlannedTransfer> Reset(int gameweek)
    {
        foreach (PlannedTransfer transfer in GetTransfers(gameweek))
        {
            ReplaceInLaterChanges(gameweek, transfer.InId, transfer.OutId);
        }

        _transfers.Remove(gameweek);
        _changes.Remove(gameweek);
        return Repair(gameweek);
    }

    /// <summary>
    /// Brings back changes from files. If real transfers have been made since then,
    /// each new player takes the planned place of the player they replaced.
    /// </summary>
    /// <returns>Planned transfers that no longer fit the real team, and were removed.</returns>
    public IReadOnlyList<PlannedTransfer> Restore(
        IReadOnlyDictionary<int, Lineup> savedChanges,
        IReadOnlyDictionary<int, List<PlannedTransfer>> savedTransfers)
    {
        foreach ((int gameweek, Lineup saved) in savedChanges.Where(item => CanPlan(item.Key)))
        {
            _changes[gameweek] = saved;
        }

        foreach ((int gameweek, List<PlannedTransfer> saved) in savedTransfers.Where(item => CanPlan(item.Key)))
        {
            SetTransfers(gameweek, saved);
        }

        return Repair(CurrentGameweek + 1);

        bool CanPlan(int gameweek) => !IsLocked(gameweek) && gameweek <= LastGameweek;
    }

    /// <summary>The players owned, with what we would get for each, and the money left.</summary>
    private record Squad(Dictionary<int, decimal> SellingPrices, decimal Bank);

    private Squad GetSquad(int gameweek)
    {
        var squad = new Squad(_startingPoint.PlayerIds.ToDictionary(id => id, id => _players[id].SellingPrice), _startingBank);
        return _transfers.Where(item => item.Key <= gameweek).Aggregate(squad, (result, item) => Apply(result, item.Value));
    }

    private Squad Apply(Squad squad, IEnumerable<PlannedTransfer> transfers)
    {
        var owned = new Dictionary<int, decimal>(squad.SellingPrices);
        decimal bank = squad.Bank;
        foreach (PlannedTransfer transfer in transfers)
        {
            bank += owned[transfer.OutId] - _players[transfer.InId].Price;
            owned.Remove(transfer.OutId);

            // Bought at today's price, so there is no profit for FPL to take half of.
            owned[transfer.InId] = _players[transfer.InId].Price;
        }

        return new Squad(owned, bank);
    }

    // FPL only counts the difference between the old and new squad. Selling A for B and then
    // B for C is one transfer, and buying A back the same gameweek is none at all.
    private static List<PlannedTransfer> Combine(IEnumerable<PlannedTransfer> transfers, PlannedTransfer added)
    {
        List<PlannedTransfer> result = [.. transfers];
        if (result.Find(item => item.InId == added.OutId) is PlannedTransfer bought)
        {
            result.Remove(bought);
            added = new PlannedTransfer(bought.OutId, added.InId);
        }

        if (added.OutId != added.InId && result.Find(item => item.OutId == added.InId) is PlannedTransfer sold)
        {
            result.Remove(sold);
            added = new PlannedTransfer(added.OutId, sold.InId);
        }

        if (added.OutId != added.InId)
        {
            result.Add(added);
        }

        return result;
    }

    private void SetTransfers(int gameweek, List<PlannedTransfer> transfers)
    {
        if (transfers is { Count: > 0 })
        {
            _transfers[gameweek] = transfers;
        }
        else
        {
            _transfers.Remove(gameweek);
        }
    }

    // Line-ups already planned for later gameweeks need the new player in the old one's place.
    private void ReplaceInLaterChanges(int gameweek, int outId, int inId)
    {
        foreach (int later in _changes.Keys.Where(key => key > gameweek).ToList())
        {
            if (!_changes[later].PlayerIds.Contains(inId))
            {
                _changes[later] = _changes[later].Replace(outId, inId);
            }
        }
    }

    // Changing one gameweek can break the plan for later ones, such as selling a player who is already gone.
    // This removes what is no longer possible and makes every line-up match the squad again.
    private List<PlannedTransfer> Repair(int fromGameweek)
    {
        List<PlannedTransfer> removed = [];
        foreach (int gameweek in _changes.Keys.Union(_transfers.Keys).Where(key => key >= fromGameweek).Order().ToList())
        {
            Squad before = GetSquad(gameweek - 1);
            List<PlannedTransfer> kept = KeepPossible(before, GetTransfers(gameweek));
            removed.AddRange(GetTransfers(gameweek).Except(kept));
            SetTransfers(gameweek, kept);

            Lineup previous = _changes.LastOrDefault(change => change.Key < gameweek).Value ?? _startingPoint;
            Lineup lineup =
                (_changes.TryGetValue(gameweek, out Lineup? planned) ? FitToSquad(planned, Apply(before, kept)) : null)
                ?? kept.Aggregate(previous, (result, transfer) => result.Replace(transfer.OutId, transfer.InId));

            if (kept.Count == 0 && IsSame(lineup, previous))
            {
                _changes.Remove(gameweek);
            }
            else
            {
                _changes[gameweek] = lineup;
            }
        }

        return removed;

        static bool IsSame(Lineup a, Lineup b) =>
            a.PlayerIds.SequenceEqual(b.PlayerIds) && a.CaptainId == b.CaptainId && a.ViceCaptainId == b.ViceCaptainId;
    }

    private List<PlannedTransfer> KeepPossible(Squad before, IEnumerable<PlannedTransfer> transfers)
    {
        List<PlannedTransfer> kept = [];
        HashSet<int> owned = [.. before.SellingPrices.Keys];
        foreach (PlannedTransfer transfer in transfers)
        {
            if (_players.TryGetValue(transfer.OutId, out SquadPlayer? leaving)
                && _players.TryGetValue(transfer.InId, out SquadPlayer? arriving)
                && leaving.Position == arriving.Position
                && arriving.CanBuy
                && before.SellingPrices.ContainsKey(leaving.Id)
                && !before.SellingPrices.ContainsKey(arriving.Id)
                && owned.Contains(leaving.Id)
                && owned.Add(arriving.Id))
            {
                owned.Remove(leaving.Id);
                kept.Add(transfer);
            }
        }

        // The club limit counts the finished squad, so check it last. The newest transfer gives way first.
        while (kept.FindLast(BreaksClubLimit) is PlannedTransfer extra)
        {
            kept.Remove(extra);
            owned.Remove(extra.InId);
            owned.Add(extra.OutId);
        }

        return kept;

        bool BreaksClubLimit(PlannedTransfer transfer)
        {
            int club = _players[transfer.InId].ClubId;
            return club != _players[transfer.OutId].ClubId
                && owned.Count(id => _players[id].ClubId == club) > MaxPlayersPerClub;
        }
    }

    // Returns null if the line-up cannot be made to fit, for example after the file was edited by hand.
    private Lineup? FitToSquad(Lineup saved, Squad squad)
    {
        Dictionary<int, decimal>.KeyCollection owned = squad.SellingPrices.Keys;
        if (saved.PlayerIds is null || saved.PlayerIds.Count != owned.Count || saved.PlayerIds.Distinct().Count() != owned.Count)
        {
            return null;
        }

        var arrivals = owned.Except(saved.PlayerIds).ToList();
        var departures = saved.PlayerIds.Except(owned).ToList();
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
            result = result.Replace(departed, arrived);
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
