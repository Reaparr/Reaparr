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
        return identifier switch
        {
            "af" or "afr" or "afrikaans" => "Afrikaans",
            "sq" or "sqi" or "alb" or "albanian" => "Albanian",
            "ar" or "ara" or "arabic" => "Arabic",
            "az" or "aze" or "azerbaijani" => "Azerbaijani",
            "bn" or "ben" or "bengali" => "Bengali",
            "bs" or "bos" or "bosnian" => "Bosnian",
            "bg" or "bul" or "bulgarian" => "Bulgarian",
            "ca" or "cat" or "catalan" => "Catalan",
            "zh" or "zho" or "chi" or "yue" or "cn" or "zhtw" or "chinese" => "Chinese",
            "hr" or "hrv" or "croatian" => "Croatian",
            "cs" or "ces" or "cze" or "czech" => "Czech",
            "da" or "dan" or "danish" or "dansk" => "Danish",
            "nl" or "nld" or "dut" or "dutch" => "Dutch",
            "en" or "eng" or "english" => "English",
            "et" or "est" or "estonian" => "Estonian",
            "fi" or "fin" or "finnish" => "Finnish",
            "vls" or "flemish" => "Flemish",
            "fr" or "fra" or "fre" or "french" => "French",
            "ka" or "kat" or "geo" or "georgian" => "Georgian",
            "de" or "deu" or "ger" or "german" => "German",
            "el" or "ell" or "gre" or "greek" => "Greek",
            "he" or "heb" or "hebrew" => "Hebrew",
            "hi" or "hin" or "hindi" => "Hindi",
            "hu" or "hun" or "hungarian" => "Hungarian",
            "is" or "isl" or "ice" or "icelandic" => "Icelandic",
            "id" or "ind" or "indonesian" => "Indonesian",
            "ga" or "gle" or "irish" => "Irish",
            "it" or "ita" or "italian" => "Italian",
            "ja" or "jpn" or "japanese" => "Japanese",
            "kn" or "kan" or "kannada" => "Kannada",
            "ko" or "kor" or "korean" => "Korean",
            "lv" or "lav" or "latvian" => "Latvian",
            "lt" or "lit" or "lithuanian" => "Lithuanian",
            "mk" or "mkd" or "mac" or "macedonian" => "Macedonian",
            "ms" or "msa" or "may" or "malay" => "Malay",
            "ml" or "mal" or "malayalam" => "Malayalam",
            "mr" or "mar" or "marathi" => "Marathi",
            "mn" or "mon" or "mongolian" => "Mongolian",
            "no" or "nor" or "nb" or "nob" or "nn" or "nno" or "norwegian" or "norwegian bokmal" => "Norwegian",
            "fa" or "fas" or "per" or "persian" => "Persian",
            "pl" or "pol" or "polish" => "Polish",
            "portuguese (brazil)" => "Portuguese (Brazil)",
            "pt" or "por" or "portuguese" => "Portuguese",
            "ro" or "ron" or "rum" or "romanian" => "Romanian",
            "rm" or "roh" or "romansh" => "Romansh",
            "ru" or "rus" or "russian" => "Russian",
            "sr" or "srp" or "serbian" => "Serbian",
            "sk" or "slk" or "slo" or "slovak" => "Slovak",
            "sl" or "slv" or "slovenian" => "Slovenian",
            "spanish (latino)" => "Spanish (Latino)",
            "es" or "spa" or "spanish" => "Spanish",
            "sv" or "swe" or "swedish" => "Swedish",
            "tl" or "tgl" or "tagalog" => "Tagalog",
            "ta" or "tam" or "tamil" => "Tamil",
            "te" or "tel" or "telugu" => "Telugu",
            "th" or "tha" or "thai" => "Thai",
            "tr" or "tur" or "turkish" => "Turkish",
            "uk" or "ukr" or "ukrainian" => "Ukrainian",
            "ur" or "urd" or "urdu" => "Urdu",
            "uz" or "uzb" or "uzbek" => "Uzbek",
            "vi" or "vie" or "vietnamese" => "Vietnamese",
            _ => null,
        };
    }
}
