using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace FplPlanner;

/// <summary>A problem we can explain to the user, such as an unknown FPL ID.</summary>
public class FplException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Downloads data from the public FPL API. It knows nothing about the window.</summary>
public class FplClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly HttpClient _http;

    // Every player and club. It is a big download, so we keep it while the app is open.
    private BootstrapDto? _bootstrap;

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
    /// Loads the squad for the profile's current gameweek, or null if it has not played one yet.
    /// FPL only shows a squad publicly once that gameweek's deadline has passed.
    /// </summary>
    public async Task<Squad?> GetCurrentSquadAsync(EntryDto profile)
    {
        if (profile.CurrentEvent is not int gameweek)
        {
            return null;
        }

        PicksDto picks = await GetAsync<PicksDto>(
            $"entry/{profile.Id}/event/{gameweek}/picks/",
            $"FPL has no team for gameweek {gameweek} yet.");

        // Picks only contain player numbers. Names, clubs and prices come from bootstrap-static.
        _bootstrap ??= await GetAsync<BootstrapDto>("bootstrap-static/", "FPL's player list was not found.");
        Dictionary<int, PlayerDto> players = _bootstrap.Elements.ToDictionary(player => player.Id);
        Dictionary<int, string> clubs = _bootstrap.Teams.ToDictionary(club => club.Id, club => club.ShortName);

        var starters = new List<SquadPlayer>();
        var bench = new List<SquadPlayer>();
        foreach (PickDto pick in picks.Picks.OrderBy(pick => pick.Position))
        {
            if (!players.TryGetValue(pick.Element, out PlayerDto? player))
            {
                // A player added to the game after we downloaded the list: fetch it fresh next time.
                _bootstrap = null;
                throw new FplException("The player list was out of date. Press the button again.");
            }

            var card = new SquadPlayer(
                player.WebName,
                clubs.GetValueOrDefault(player.Team, "?"),
                (PlayerPosition)player.ElementType,
                player.NowCost / 10m, // FPL stores £7.5m as 75.
                pick.IsCaptain ? "C" : pick.IsViceCaptain ? "V" : "");

            // Positions 1-11 are the starting team, 12-15 are the bench.
            (pick.Position <= 11 ? starters : bench).Add(card);
        }

        return new Squad(gameweek, picks.ActiveChip, starters, bench);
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
