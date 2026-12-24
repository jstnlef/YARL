using System.Text.RegularExpressions;

namespace YARL.Catalog;

public readonly partial record struct SongHash(string Value)
{
    public override string ToString() => Value;

    public static bool TryParse(string? value, out SongHash songHash)
    {
        if (value is not null && SongHashRegex().IsMatch(value))
        {
            songHash = new SongHash(value.ToLowerInvariant());
            return true;
        }

        songHash = default;
        return false;
    }

    [GeneratedRegex("^[a-fA-F0-9]{40}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex SongHashRegex();
}
