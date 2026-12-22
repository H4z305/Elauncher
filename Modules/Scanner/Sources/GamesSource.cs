using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EmilyLauncher.Modules.Scanner.Sources;

internal sealed class GamesSource : IProgramSource
{
    public string Id => "games";

    public Task<IReadOnlyList<ProgramRecord>> ScanAsync(CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<ProgramRecord>>(() =>
        {
            var games = Games.Installed();
            return games.Select(g => new ProgramRecord(
                Key: $"game:{g.Source}:{g.Id}",
                Name: g.Name,
                Publisher: g.Source == "steam" ? "Steam" : "Epic Games",
                Exe: g.Launch,
                Args: "",
                Kind: "game",
                Sources: [Id],
                WingetId: null,
                Aumid: null,
                SuggestedCat: "Games",
                Tags: [g.Source, $"gameid:{g.Id}"])).ToList();
        }, ct);
    }
}
