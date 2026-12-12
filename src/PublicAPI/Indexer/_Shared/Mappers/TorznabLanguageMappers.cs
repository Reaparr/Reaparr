namespace Reaparr.PublicAPI;

public static class TorznabLanguageMappers
{
    // Sonarr and Radarr match Torznab attributes by language name, not ISO code.
    public static string? ToTorznabLanguage(this StreamLanguage language)
    {
        var tag = language.LanguageTag.AsSpan();
        var name = GetName(language.LanguageCode);
        var separator = tag.IndexOf('-');
        if (separator < 0)
            return name ?? GetName(tag);

        var primary = tag[..separator];
        if (primary.Length is not (2 or 3) || !TryGetRegion(tag[(separator + 1)..], out var region))
            return name;

        name ??= GetName(primary);
        if (name == "Portuguese" && primary is "pt" or "por" && region is "br")
            return "Portuguese (Brazil)";

        if (name == "Spanish" && primary is "es" or "spa" && IsLatinAmericanSpanish(region))
            return "Spanish (Latino)";

        return name;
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

    private static bool IsLatinAmericanSpanish(ReadOnlySpan<char> region) =>
        region
            is "419"
                or "ar"
                or "bo"
                or "cl"
                or "co"
                or "cr"
                or "cu"
                or "do"
                or "ec"
                or "gt"
                or "hn"
                or "mx"
                or "ni"
                or "pa"
                or "pe"
                or "pr"
                or "py"
                or "sv"
                or "uy"
                or "ve";

    private static string? GetName(ReadOnlySpan<char> identifier)
    {
        if (identifier.IsEmpty)
            return null;

        if (identifier is "cn" or "zhtw")
            return "Chinese";
        if (identifier is "flemish")
            return "Flemish";

        var language = StreamLanguageMapper.FindByIdentifier(identifier) ?? StreamLanguageMapper.FindByName(identifier);
        return language?.Tag switch
        {
            "nb" or "nn" => "Norwegian",
            "vls" => "Flemish",
            "yue" => "Chinese",
            "es-419" => "Spanish (Latino)",
            "fil" or "gu" or "pa" or "zu" => null,
            _ => language?.Name,
        };
    }
}
