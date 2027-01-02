# FPL Planner

A Windows desktop app for planning a Fantasy Premier League team. Built with C#, WPF and .NET 10.

I wanted to see what I could do with Claude in an evening. This is the result.

## Download

1. Download the `FplPlanner` zip from the [latest release](https://github.com/Aleksthor/Fantasy-Football-Companion/releases/latest).
2. Extract the whole zip. The `.exe` needs the files next to it.
3. Run `FplPlanner.exe`. You don't need to install .NET.

The app isn't signed, so Windows may warn you that it's from an unknown publisher. Choose **More info > Run anyway** to open it.

To load your team, type your FPL ID on the **My team** page and press **Save**. Your ID is the number after `/entry/` in the address of your Points page on the FPL website.

## Pages

- **My team**: your squad for each gameweek, who each player faces, projected points for each match, planned substitutions and transfers from your shortlist, with free transfers, points hits, budget and team value. The transfer list is sorted by projected points in the next five matches. A box under the team suggests the three best transfers to add to your plan, by projected points gained over five gameweeks after any points hit. Go back to a finished gameweek to see the points each player got.
- **Shortlist**: players you are keeping an eye on, one list per position, with their stats, next five matches with projected points, projected finish and your own estimate.
- **Teams**: the league table now and where each team ends up at the same rate, next to your own final table, where you drag teams into place and type a points range.
- **Optimal team**: the teams with the most projected points, over the next five gameweeks and the rest of the season. One tab picks 15 players from your shortlist as if transfers were free. The other finds the best transfers from your real team, minus points hits. Both stay within what you can spend.
- **Formula**: the formula behind every projection, yours to change. Pick a player and watch their projected points change while you drag the sliders or rewrite the formula. The other pages use it once you press **Save**.

## How points are projected

This is the default formula. You can change all of it on the **Formula** page, and reset it when you want.

1. **Form**: 60% the last 5 matches and 40% the last 15. Matches a player missed count as 0.
2. **Past seasons**: the average of up to 5 seasons, where newer ones count more. Seasons a player wasn't in are skipped. A player with no past seasons gets what new players at the same position and starting price have scored before.
3. **Together**: before gameweek 1 only past seasons count. After 10 matches it's half form and half past seasons, and form keeps growing from there. For players with no past seasons, form takes over sooner: it's half and half after 4 matches.
4. **Your estimate**, if you typed one, counts as your total divided by 38 matches. It counts fully before gameweek 1 and fades to nothing by the end of the season.

That gives a rate per match, which is then shared out over the remaining matches. Home matches, and matches against teams you expect to finish low, get more. The default formula is in `FormulaSheet.cs`, and the points expected from a starting price are in `NewPlayerRate.cs`.

On the Formula page, **Numbers** has the weights and **Steps** has the formula itself, one line at a time. You can add your own of both. Steps can also use things the default doesn't, such as minutes, xG, defensive contributions, home and away form, FPL's difficulty rating and how many goals the opponent scores and lets in. For example, `average_last(5, if(was_home, points))` is the average of the last 5 home matches.

Your FPL ID, planned substitutions and transfers, shortlist, estimates, final table and formula are saved in `%AppData%\FplPlanner`.

The Optimal team page uses Google's [OR-Tools](https://developers.google.com/optimization), which Visual Studio downloads the first time you build.

## Build it yourself

1. Install Visual Studio 2026 with the **.NET desktop development** workload.
2. Open `FplPlanner.slnx`.
3. Press **F5**.

Or, from a terminal: `dotnet run --project src/FplPlanner`
