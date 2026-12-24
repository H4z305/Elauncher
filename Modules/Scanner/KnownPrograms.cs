using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EmilyLauncher.Modules.Scanner;

/// <param name="By">The name is an ordinary word: the publisher, id or file name has to agree as well.</param>
/// <param name="Exact">Only this exact name counts, not a longer name that starts with it.</param>
internal sealed record KnownProgram(string Name, string Cat, string[] Exes, string[] Ids, string[] AlsoCalled, string By, bool Exact, bool Gpu, int Port)
{
    public bool IsHelper => Cat == KnownPrograms.Helpers;
}

/// <summary>Data/known-programs.txt, ready for look-ups. The file explains its own format.</summary>
internal static class KnownPrograms
{
    public const string Helpers = "Helpers";

    public static readonly IReadOnlyList<KnownProgram> All;
    public static readonly IReadOnlyList<(string[] Words, string Cat)> Words;
    /// <summary>AtStart: "uninstall *" counts at the start of a name; the others at its end.</summary>
    public static readonly IReadOnlyList<(string[] Words, bool AtStart)> HelperWords;

    private static readonly Dictionary<string, KnownProgram> Names = new(), Leads = new();
    private static readonly Dictionary<string, KnownProgram> Exes = new(StringComparer.OrdinalIgnoreCase), Ids = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<(string Prefix, KnownProgram Program)> IdPrefixes = new();

    static KnownPrograms()
    {
        using var stream = typeof(KnownPrograms).Assembly.GetManifestResourceStream("known-programs.txt")!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        (All, Words, HelperWords) = Parse(reader.ReadToEnd());
        foreach (var p in All)
        {
            foreach (var n in p.AlsoCalled.Prepend(p.Name)) Names.TryAdd(Key(n), p);
            if (!p.Exact && p.By.Length == 0) Leads.TryAdd(Key(p.Name), p);
            foreach (var e in p.Exes) Exes.TryAdd(e, p);
            foreach (var id in p.Ids)
                if (id.EndsWith('*')) IdPrefixes.Add((id[..^1], p)); else Ids.TryAdd(id, p);
        }
        IdPrefixes.Sort((a, b) => b.Prefix.Length - a.Prefix.Length);   // the closest one first
    }

    internal static (List<KnownProgram> Programs, List<(string[], string)> Words, List<(string[], bool)> HelperWords) Parse(string text)
    {
        var programs = new List<KnownProgram>();
        var words = new List<(string[], string)>();
        var helperWords = new List<(string[], bool)>();
        var group = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[') { group = line.Trim('[', ']'); continue; }
            if (group == "Words")
            {
                int eq = line.LastIndexOf('=');
                words.Add((WordsOf(line[..eq]), line[(eq + 1)..].Trim()));
            }
            else if (group == "Helper words") helperWords.Add((WordsOf(line.TrimEnd('*')), line.EndsWith('*')));
            else
            {
                var c = line.Split('|').Select(x => x.Trim()).Concat(Enumerable.Repeat("", 5)).ToArray();
                string[] List(int i) => c[i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var extras = c[4];
                int by = extras.IndexOf("by=", StringComparison.Ordinal);
                var flags = (by < 0 ? extras : extras[..by]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                int.TryParse(flags.FirstOrDefault(f => f.StartsWith("port=", StringComparison.Ordinal))?[5..], out int port);
                programs.Add(new KnownProgram(c[0], group, List(1), List(2), List(3), by < 0 ? "" : extras[(by + 3)..].Trim(),
                    flags.Contains("exact"), flags.Contains("gpu"), port));
            }
        }
        return (programs, words, helperWords);
    }

    public static KnownProgram? ByName(string name) => Names.GetValueOrDefault(Key(name));
    public static KnownProgram? ByExe(string stem) => stem.Length == 0 ? null : Exes.GetValueOrDefault(stem);

    public static KnownProgram? ById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (Ids.TryGetValue(id, out var hit)) return hit;
        foreach (var (prefix, program) in IdPrefixes)
            if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return program;
        return null;
    }

    /// <summary>The longest known name that the words start with: "Blender Launcher Extra" is Blender.</summary>
    public static KnownProgram? ByLead(IReadOnlyList<string> words)
    {
        for (int n = words.Count - 1; n > 0; n--)
            if (Leads.TryGetValue(string.Concat(words.Take(n)), out var hit)) return hit;
        return null;
    }

    /// <summary>"7-Zip" and "7Zip" are one name, "Notepad" and "Notepad++" are two.</summary>
    internal static string Key(string s) => string.Concat(WordsOf(s));

    /// <summary>Whole words in lower case, without the Arabic article.</summary>
    internal static string[] WordsOf(string s)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        void Flush()
        {
            if (word.Length == 0) return;
            var w = word.ToString();
            words.Add(w.Length > 4 && w.StartsWith("ال", StringComparison.Ordinal) ? w[2..] : w);
            word.Clear();
        }
        foreach (var ch in s)
            if (char.IsLetterOrDigit(ch) || ch is '+' or '#') word.Append(char.ToLowerInvariant(ch)); else Flush();
        Flush();
        return words.ToArray();
    }
}
