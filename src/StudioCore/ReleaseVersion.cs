using System.Globalization;
using System.Text.Json;

namespace StreamSys32.Studio;

public static class ReleaseVersion
{
    public static bool TryParse(string? value, out Version version)
    {
        version = new Version(0, 0, 0);
        if (value is null || value.Length > 12) return false;
        var parts = value.Split('.');
        if (parts.Length != 3 || parts.Any(p => p.Length is < 1 or > 3 ||
            (p.Length > 1 && p[0] == '0') || p.Any(c => !char.IsAsciiDigit(c)))) return false;
        version = new Version(int.Parse(parts[0], CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture));
        return true;
    }

    public static Version ParseLatest(string json, string requiredAsset)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        var root = doc.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            throw new FormatException("Not a stable release.");
        var tag = root.GetProperty("tag_name").GetString();
        if (tag is null || !tag.StartsWith("v", StringComparison.Ordinal) || !TryParse(tag[1..], out var version))
            throw new FormatException("Invalid release tag.");
        if (!root.GetProperty("assets").EnumerateArray().Any(asset =>
            asset.GetProperty("name").GetString() == requiredAsset))
            throw new FormatException("Release asset unavailable.");
        return version;
    }
}
