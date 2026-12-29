using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace FplPlanner;

/// <summary>A problem we can explain to the user, such as an unknown FPL ID.</summary>
public class FplException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Everything the My Team page needs.</summary>
public record SeasonData(
    TeamPlan Plan,
    int FirstGameweek,
    FixtureList Fixtures,
    LeagueTable Table,
    IReadOnlyDictionary<int, DateTimeOffset> Deadlines,
    IReadOnlyDictionary<int, int> AverageScores);

/// <summary>Everything the Shortlist page needs.</summary>
public record PlayerPool(IReadOnlyList<PlayerStats> Players, FixtureList Fixtures, LeagueTable Table);

/// <summary>Downloads data from the public FPL API. It knows nothing about the window.</summary>
public class FplClient
{
    private const string FreeHit = "freehit";
    private const string Wildcard = "wildcard";
    private const string BenchBoost = "bboost";
    private const string TripleCaptain = "3xc";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly HttpClient _http;

    public FplClient(HttpClient http)
    {
        _http = http;
        _http.BaseAddress = new Uri("https://fantasy.premierleague.com/api/");
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("FplPlanner/1.0");
    }

    /// <summary>Finds an FPL profile. Throws <see cref="FplException"/> if there is none with this ID.</summary>
    public Task<EntryDto> GetProfileAsync(int fplId) =>
        GetAsync<EntryDto>($"entry/{fplId}/", $"No FPL profile found with ID {fplId}.");

    /// <summary>
    /// Loads the profile's team and the season's matches, or null if it has not played a gameweek yet.
    /// FPL only shows a team publicly once that gameweek's deadline has passed.
    /// </summary>
    public async Task<SeasonData?> GetSeasonAsync(EntryDto profile)
    {
        if (profile.CurrentEvent is not int gameweek)
        {
            return null;
        }

        // Start every download first, then wait for each, so that they run at the same time.
        Task<PicksDto> picksTask = GetPicksAsync(profile.Id, gameweek);
        Task<BootstrapDto> bootstrapTask = GetBootstrapAsync();
        Task<List<FixtureDto>> fixturesTask = GetFixturesAsync();
        Task<List<TransferDto>> transfersTask =
            GetAsync<List<TransferDto>>($"entry/{profile.Id}/transfers/", "FPL has no transfers for this team.");
        Task<HistoryDto> historyTask =
            GetAsync<HistoryDto>($"entry/{profile.Id}/history/", "FPL has no history for this team.");
        await Task.WhenAll(picksTask, bootstrapTask, fixturesTask, transfersTask, historyTask);

        PicksDto picks = await picksTask;
        BootstrapDto bootstrap = await bootstrapTask;

        // A Free Hit team only lasts one gameweek. The team before it is the one that carries on.
        PicksDto lastingPicks = picks;
        for (int earlier = gameweek - 1; lastingPicks.ActiveChip == FreeHit && earlier >= 1; earlier--)
        {
            lastingPicks = await GetPicksAsync(profile.Id, earlier);
        }

        Dictionary<int, SquadPlayer> players = BuildPlayers(bootstrap, await transfersTask, await historyTask);
        if (picks.Picks.Concat(lastingPicks.Picks).Any(pick => !players.ContainsKey(pick.Element)))
        {
            throw new FplException("The player list was out of date. Press the button again.");
        }

        var plan = new TeamPlan(
            players,
            gameweek,
            bootstrap.Events.Max(item => item.Id),
            ToLineup(picks),
            UndoAutomaticSubs(ToLineup(lastingPicks), lastingPicks.AutomaticSubs),
            ToMillions(lastingPicks.EntryHistory.Bank),
            CountFreeTransfers(await historyTask));

        return new SeasonData(
            plan,
            (await historyTask).Current.Select(item => item.Event).DefaultIfEmpty(gameweek).Min(),
            new FixtureList(await fixturesTask, bootstrap.Teams),
            new LeagueTable(await fixturesTask, bootstrap.Teams),
            bootstrap.Events.ToDictionary(item => item.Id, item => item.DeadlineTime),
            bootstrap.Events.ToDictionary(item => item.Id, item => item.AverageEntryScore));
    }

    /// <summary>Loads the team that played a gameweek whose deadline has passed, and the points each player got.</summary>
    public async Task<GameweekResult> GetResultAsync(int fplId, int gameweek)
    {
        Task<PicksDto> picksTask = GetPicksAsync(fplId, gameweek);
        Task<LiveDto> liveTask = GetAsync<LiveDto>($"event/{gameweek}/live/", $"FPL has no points for gameweek {gameweek} yet.");
        await Task.WhenAll(picksTask, liveTask);

        PicksDto picks = await picksTask;
        Dictionary<int, LivePlayerDto> live = (await liveTask).Elements.ToDictionary(player => player.Id);
        return new GameweekResult(
            ToLineup(picks),
            picks.Picks.ToDictionary(pick => pick.Element, pick => ToResult(pick, live.GetValueOrDefault(pick.Element))),
            picks.EntryHistory.EventTransfersCost,
            picks.ActiveChip switch
            {
                FreeHit => "Free Hit",
                Wildcard => "Wildcard",
                BenchBoost => "Bench Boost",
                TripleCaptain => "Triple Captain",
                _ => picks.ActiveChip,
            });

        static PlayerResult ToResult(PickDto pick, LivePlayerDto? player) => new(
            player?.Stats.TotalPoints ?? 0,
            player?.Stats.Minutes ?? 0,
            pick.Multiplier,
            player?.Explain.Select(match => match.Fixture).ToHashSet() ?? []);
    }

    /// <summary>Loads every player's season so far, and the matches. This needs no FPL ID.</summary>
    public async Task<PlayerPool> GetPlayerPoolAsync()
    {
        Task<BootstrapDto> bootstrapTask = GetBootstrapAsync();
        Task<List<FixtureDto>> fixturesTask = GetFixturesAsync();
        await Task.WhenAll(bootstrapTask, fixturesTask);

        BootstrapDto bootstrap = await bootstrapTask;
        Dictionary<int, ClubDto> clubs = bootstrap.Teams.ToDictionary(club => club.Id);
        List<PlayerStats> players = bootstrap.Elements
            .Select(player => new PlayerStats(
                player.Id,
                player.Code,
                player.WebName,
                $"{player.FirstName} {player.SecondName}",
                player.Team,
                clubs[player.Team].ShortName,
                clubs[player.Team].Name,
                (PlayerPosition)player.ElementType,
                player.CanSelect,
                ToMillions(player.NowCost),
                ToMillions(player.NowCost - player.CostChangeStart),
                player.TotalPoints,
                player.Minutes,
                player.SavesPer90,
                player.DefensiveContributionPer90,
                player.ExpectedGoalsPer90,
                player.ExpectedAssistsPer90))
            .ToList();

        return new PlayerPool(
            players,
            new FixtureList(await fixturesTask, bootstrap.Teams),
            new LeagueTable(await fixturesTask, bootstrap.Teams));
    }

    /// <summary>Loads one player's matches this season and their earlier seasons.</summary>
    public Task<PlayerSummaryDto> GetPlayerSummaryAsync(int playerId) =>
        GetAsync<PlayerSummaryDto>($"element-summary/{playerId}/", "FPL has no history for one of the players.");

    /// <summary>Works out the league table from every result so far. This needs no FPL ID.</summary>
    public async Task<LeagueTable> GetLeagueTableAsync()
    {
        Task<BootstrapDto> bootstrapTask = GetBootstrapAsync();
        Task<List<FixtureDto>> fixturesTask = GetFixturesAsync();
        await Task.WhenAll(bootstrapTask, fixturesTask);

        return new LeagueTable(await fixturesTask, (await bootstrapTask).Teams);
    }

    private Task<BootstrapDto> GetBootstrapAsync() =>
        GetAsync<BootstrapDto>("bootstrap-static/", "FPL's player list was not found.");

    private Task<List<FixtureDto>> GetFixturesAsync() =>
        GetAsync<List<FixtureDto>>("fixtures/", "FPL's fixture list was not found.");

    private Task<PicksDto> GetPicksAsync(int fplId, int gameweek) =>
        GetAsync<PicksDto>($"entry/{fplId}/event/{gameweek}/picks/", $"FPL has no team for gameweek {gameweek} yet.");

    private static Dictionary<int, SquadPlayer> BuildPlayers(
        BootstrapDto bootstrap, List<TransferDto> transfers, HistoryDto history)
    {
        Dictionary<int, string> clubs = bootstrap.Teams.ToDictionary(club => club.Id, club => club.ShortName);

        // What we last paid for each player. Free Hit transfers were undone, so they do not count.
        HashSet<int> freeHits = history.Chips.Where(chip => chip.Name == FreeHit).Select(chip => chip.Event).ToHashSet();
        Dictionary<int, int> pricesPaid = transfers
            .Where(transfer => !freeHits.Contains(transfer.Event))
            .GroupBy(transfer => transfer.ElementIn)
            .ToDictionary(group => group.Key, group => group.MaxBy(transfer => transfer.Time)!.ElementInCost);

        return bootstrap.Elements.ToDictionary(player => player.Id, player =>
        {
            // Never transferred in means owned from the start, so we paid the season's opening price.
            int paid = pricesPaid.GetValueOrDefault(player.Id, player.NowCost - player.CostChangeStart);
            return new SquadPlayer(
                player.Id,
                player.Code,
                player.WebName,
                player.Team,
                clubs.GetValueOrDefault(player.Team, "?"),
                (PlayerPosition)player.ElementType,
                ToMillions(player.NowCost),
                ToMillions(player.NowCost - player.CostChangeStart),
                ToMillions(SellingPrice(paid, player.NowCost)),
                player.TotalPoints,
                player.Minutes,
                player.CanSelect);
        });
    }

    // FPL does not publish how many free transfers a team has, so replay the season and count.
    // The first gameweek has unlimited transfers. Wildcard and Free Hit gameweeks leave the saved ones untouched.
    private static int CountFreeTransfers(HistoryDto history)
    {
        HashSet<int> unlimited = history.Chips
            .Where(chip => chip.Name is FreeHit or Wildcard)
            .Select(chip => chip.Event)
            .ToHashSet();
        return history.Current
            .OrderBy(gameweek => gameweek.Event)
            .Skip(1)
            .Where(gameweek => !unlimited.Contains(gameweek.Event))
            .Aggregate(1, (free, gameweek) => TeamPlan.NextFreeTransfers(free, gameweek.EventTransfers));
    }

    // FPL gives back half of a price rise, rounded down to £0.1m, but all of a price drop.
    private static int SellingPrice(int paid, int now) => now <= paid ? now : paid + (now - paid) / 2;

    private static decimal ToMillions(int tenths) => tenths / 10m;

    private static Lineup ToLineup(PicksDto picks) => new(
        picks.Picks.OrderBy(pick => pick.Position).Select(pick => pick.Element).ToList(),
        picks.Picks.FirstOrDefault(pick => pick.IsCaptain)?.Element ?? 0,
        picks.Picks.FirstOrDefault(pick => pick.IsViceCaptain)?.Element ?? 0);

    // Automatic substitutions only count for the gameweek they happened in.
    private static Lineup UndoAutomaticSubs(Lineup lineup, List<AutomaticSubDto> subs)
    {
        List<int> ids = [.. lineup.PlayerIds];
        foreach (AutomaticSubDto sub in Enumerable.Reverse(subs))
        {
            int cameOn = ids.IndexOf(sub.ElementIn);
            int wentOff = ids.IndexOf(sub.ElementOut);
            if (cameOn >= 0 && wentOff >= 0)
            {
                (ids[cameOn], ids[wentOff]) = (ids[wentOff], ids[cameOn]);
            }
        }

        return lineup with { PlayerIds = ids };
    }

    private async Task<T> GetAsync<T>(string path, string notFoundMessage)
    {
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(path);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new FplException(notFoundMessage);
            }

            if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                throw new FplException("FPL is updating right now. Try again in a little while.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new FplException($"FPL answered with an error ({(int)response.StatusCode}). Try again later.");
            }

            return await response.Content.ReadFromJsonAsync<T>(JsonOptions)
                ?? throw new FplException("FPL sent an empty answer. Try again later.");
        }
        catch (HttpRequestException error)
        {
            throw new FplException("Could not reach FPL. Check your internet connection.", error);
        }
        catch (TaskCanceledException error)
        {
            throw new FplException("FPL took too long to answer. Try again.", error);
        }
        catch (JsonException error)
        {
            throw new FplException("FPL sent something this app does not understand.", error);
        }
    }
}
