using System.Globalization;
using IPTVISION.Models;

namespace IPTVISION.ViewModels;

/// <summary>Un titolo visto fino in fondo e quando (null = prima che le app lo ricordassero).</summary>
public sealed record Seen(Title Title, DateTimeOffset? At)
{
    public string Name { get; } = TextHelpers.Normalize(Title.Name);
}

/// <summary>
/// "Visti" come un album di ricordi: mese per mese, dall'ultimo. In fondo quelli senza data, per decennio di uscita e dalla A alla Z.
/// Le stesse regole di PWA/shared/seen.ts.
/// </summary>
public static class SeenTitles
{
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

    private static int Decade(Title t) => t.Year is { Length: >= 4 } y && int.TryParse(y[..4], out var n) && n >= 1900 ? n / 10 * 10 : 0;

    private static string Group(Seen s)
    {
        if (s.At is not { } at) return "Visti in passato · " + (Decade(s.Title) is > 0 and var d ? $"Anni {d}" : "Senza anno");
        var month = at.LocalDateTime.ToString("MMMM yyyy", Italian);
        return char.ToUpper(month[0], Italian) + month[1..];
    }

    public static List<(string Name, List<Title> Titles)> Groups(IEnumerable<Seen> list) =>
        list.OrderByDescending(s => s.At ?? DateTimeOffset.MinValue).ThenByDescending(s => Decade(s.Title)).ThenBy(s => s.Name, StringComparer.Ordinal)
            .GroupBy(Group).Select(g => (g.Key, g.Select(s => s.Title).ToList())).ToList();

    /// <summary>Quelli con tutte le parole di <paramref name="q"/> nel nome, anche a metà parola.</summary>
    public static IEnumerable<Seen> Matching(this IEnumerable<Seen> list, string q)
    {
        var words = TextHelpers.Normalize(q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return list.Where(s => words.All(w => s.Name.Contains(w, StringComparison.Ordinal)));
    }
}
