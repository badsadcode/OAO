using System.Text.RegularExpressions;

namespace OAO.Engine;

/// <summary>Converts OBS file filters ("Images (*.png *.jpg);;All Files (*.*)") to Windows dialog filters.</summary>
public static partial class PathFilter
{
    public static string ToWin32(string? obsFilter)
    {
        if (string.IsNullOrWhiteSpace(obsFilter)) return "All files (*.*)|*.*";
        var parts = new List<string>();
        foreach (var entry in obsFilter.Split(";;", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = Patterns().Match(entry);
            var patterns = m.Success ? string.Join(';', m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)) : "*.*";
            parts.Add($"{entry.Replace("|", "")}|{patterns}");
        }
        return string.Join('|', parts);
    }

    [GeneratedRegex(@"\(([^)]*)\)\s*$")]
    private static partial Regex Patterns();
}
