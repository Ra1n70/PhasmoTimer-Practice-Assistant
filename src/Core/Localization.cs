using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhasmoTimer;

/// <summary>Presentation-only translation. Protocol roles, sources and timers remain unchanged.</summary>
public static class Localization
{
    public const string Chinese = "zh-CN", English = "en";
    static readonly IReadOnlyDictionary<string, string> english = Load();
    static readonly Regex phrases = new(string.Join("|", english.Keys.OrderByDescending(x => x.Length).ThenBy(x => x, StringComparer.Ordinal).Select(Regex.Escape)), RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static IReadOnlyDictionary<string, string> Load()
    {
        using var stream = typeof(Localization).Assembly.GetManifestResourceStream("Core.Resources.en.json")
            ?? throw new InvalidOperationException("English localization resource is missing");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException("English localization resource is invalid");
    }
    public static string Normalize(string? language) => language?.Equals(English, StringComparison.OrdinalIgnoreCase) == true || language?.StartsWith("en-", StringComparison.OrdinalIgnoreCase) == true ? English : Chinese;
    public static string Translate(string text, string? language) => Normalize(language) == English ? phrases.Replace(text, match => english[match.Value]) : text;
}
