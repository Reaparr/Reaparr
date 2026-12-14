namespace Reaparr.PublicAPI;

public static class TorznabLanguageMappers
{
    // Sonarr and Radarr match Torznab attributes by language name, not ISO code.
    public static string? ToTorznabLanguage(this StreamLanguage language)
    {
        var tag = language.LanguageTag.AsSpan();
        var separator = tag.IndexOf('-');
        if (separator < 0)
            return StreamLanguageMapper.GetTorznabName(language.LanguageCode)
                ?? StreamLanguageMapper.GetTorznabName(tag);

        var primary = tag[..separator];
        if (primary.Length is not (2 or 3) || !TryGetRegion(tag[(separator + 1)..], out var region))
            return StreamLanguageMapper.GetTorznabName(language.LanguageCode);

        return StreamLanguageMapper.GetTorznabName(language.LanguageCode, primary, region)
            ?? StreamLanguageMapper.GetTorznabName(primary, primary, region);
    }

    // Plex stores lowercase tags. A script can precede the region, and private-use text is not a region.
    private static bool TryGetRegion(ReadOnlySpan<char> suffix, out ReadOnlySpan<char> region)
    {
        region = default;
        var first = true;
        var privateUse = false;
        var needsValue = false;
        foreach (var range in suffix.Split('-'))
        {
            var part = suffix[range];
            if (part.Length is 0 or > 8)
                return false;

            foreach (var c in part)
                if (!char.IsAsciiLetterOrDigit(c))
                    return false;

            if (privateUse)
            {
                needsValue = false;
                continue;
            }

            if (part is "x")
            {
                privateUse = true;
                needsValue = true;
                continue;
            }

            if (first && part.Length == 4 && part.IndexOfAnyExceptInRange('a', 'z') < 0)
            {
                first = false;
                continue;
            }

            if (
                !region.IsEmpty
                || !(
                    part.Length == 2 && part.IndexOfAnyExceptInRange('a', 'z') < 0
                    || part.Length == 3 && part.IndexOfAnyExceptInRange('0', '9') < 0
                )
            )
                return false;

            region = part;
            first = false;
        }

        return !needsValue;
    }
}
