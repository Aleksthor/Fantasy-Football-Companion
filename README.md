# FPL Planner

A Windows desktop app for planning a Fantasy Premier League team. Built with C#, WPF and .NET 10.

## Run it

1. Install Visual Studio 2026 with the **.NET desktop development** workload.
2. Open `FplPlanner.slnx`.
3. Press **F5**.

Or, from a terminal: `dotnet run --project src/FplPlanner`

## Pages

- **My team**: your squad for each gameweek, who each player faces, projected points for each match, planned substitutions and transfers from your shortlist, with free transfers, points hits, budget and team value. The transfer list is sorted by projected points in the next five matches. Go back to a finished gameweek to see the points each player got.
- **Shortlist**: players you are keeping an eye on, one list per position, with their stats, next five matches with projected points, projected points finish and your own estimate.
- **Teams**: the league table now and where each team ends up at the same rate, next to your own final table, where you drag teams into place and type a points range.
- **Optimal team**: the teams with the most projected points, over the next five gameweeks and the rest of the season. One tab picks 15 players from your shortlist as if transfers were free. The other finds the best transfers from your real team, minus points hits. Both stay within what you can spend.

Projected points share out what a player has left of your estimate (or their same-rate finish) over their remaining matches. Home matches, and matches against teams you expect to finish low, get more. The numbers to tune are at the top of `MatchProjections.cs`.

Your FPL ID, planned substitutions and transfers, shortlist, estimates and final table are saved in `%AppData%\FplPlanner`.

The Optimal team page uses Google's [OR-Tools](https://developers.google.com/optimization), which Visual Studio downloads the first time you build.
