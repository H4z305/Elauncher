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
                Publisher: g.Source switch { "steam" => "Steam", "epic" => "Epic Games", _ => "GOG" },
                Exe: g.Launch,
                Args: "",
                Kind: "game",
                Sources: [Id],
                WingetId: null,
                Aumid: null,
                SuggestedCat: "",
                Tags: [g.Source, $"gameid:{g.Id}"],
                File: g.Exe.Length > 0 ? g.Exe : g.Dir)).ToList();
        }, ct);
    }
}
