using System.Collections.Frozen;

namespace Reaparr.Domain;

public static class StreamLanguageMapper
{
    public sealed record Definition(string Name, string Code, string Tag);

    private static readonly FrozenDictionary<string, Definition> _byName;
    private static readonly FrozenDictionary<string, Definition> _byIdentifier;
    private static readonly FrozenDictionary<string, string[]> _equivalentsByCanonical;

    static StreamLanguageMapper()
    {
        var names = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        var identifiers = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        var equivalents = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        void Add(string name, string code, string tag, string? alternateCode = null, string? alternateName = null)
        {
            var language = new Definition(name, code, tag);
            names.Add(name, language);
            if (alternateName is not null)
                names.Add(alternateName, language);

            // Regional names share a code with the base language, but have their own tag.
            if (!tag.Contains('-') && code != tag)
                identifiers.Add(code, language);
            identifiers.Add(tag, language);
            if (alternateCode is not null)
                identifiers.Add(alternateCode, language);

            var canonical = GetCanonicalIdentifier(language);
            equivalents[canonical] = tag.Contains('-')
                ? [tag]
                : new[] { code, tag, alternateCode }
                    .OfType<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
        }

        Add("Afrikaans", "afr", "af");
        Add("Albanian", "sqi", "sq", "alb");
        Add("Arabic", "ara", "ar");
        Add("Azerbaijani", "aze", "az");
        Add("Bengali", "ben", "bn");
        Add("Bosnian", "bos", "bs");
        Add("Bulgarian", "bul", "bg");
        Add("Cantonese", "yue", "yue");
        Add("Catalan", "cat", "ca");
        Add("Chinese", "zho", "zh", "chi");
        Add("Croatian", "hrv", "hr");
        Add("Czech", "ces", "cs", "cze");
        Add("Danish", "dan", "da", alternateName: "Dansk");
        Add("Dutch", "nld", "nl", "dut");
        Add("English", "eng", "en");
        Add("Estonian", "est", "et");
        Add("Filipino", "fil", "fil");
        Add("Finnish", "fin", "fi");
        Add("French", "fra", "fr", "fre");
        Add("Georgian", "kat", "ka", "geo");
        Add("German", "deu", "de", "ger");
        Add("Greek", "ell", "el", "gre");
        Add("Gujarati", "guj", "gu");
        Add("Hebrew", "heb", "he");
        Add("Hindi", "hin", "hi");
        Add("Hungarian", "hun", "hu");
        Add("Icelandic", "isl", "is", "ice");
        Add("Indonesian", "ind", "id");
        Add("Irish", "gle", "ga");
        Add("Italian", "ita", "it");
        Add("Japanese", "jpn", "ja");
        Add("Kannada", "kan", "kn");
        Add("Korean", "kor", "ko");
        Add("Latvian", "lav", "lv");
        Add("Lithuanian", "lit", "lt");
        Add("Macedonian", "mkd", "mk", "mac");
        Add("Malay", "msa", "ms", "may");
        Add("Malayalam", "mal", "ml");
        Add("Marathi", "mar", "mr");
        Add("Mongolian", "mon", "mn");
        Add("Norwegian", "nor", "no");
        Add("Norwegian Bokmål", "nob", "nb", alternateName: "Norwegian Bokmal");
        Add("Norwegian Nynorsk", "nno", "nn");
        Add("Persian", "fas", "fa", "per");
        Add("Polish", "pol", "pl");
        Add("Portuguese", "por", "pt");
        Add("Portuguese (Brazil)", "por", "pt-br", alternateName: "Brazilian Portuguese");
        Add("Punjabi", "pan", "pa");
        Add("Romanian", "ron", "ro", "rum");
        Add("Romansh", "roh", "rm");
        Add("Russian", "rus", "ru");
        Add("Serbian", "srp", "sr");
        Add("Slovak", "slk", "sk", "slo");
        Add("Slovenian", "slv", "sl");
        Add("Spanish", "spa", "es");
        Add("Spanish (Latin America)", "spa", "es-419", alternateName: "Spanish (Latino)");
        Add("Swedish", "swe", "sv");
        Add("Tagalog", "tgl", "tl");
        Add("Tamil", "tam", "ta");
        Add("Telugu", "tel", "te");
        Add("Thai", "tha", "th");
        Add("Turkish", "tur", "tr");
        Add("Ukrainian", "ukr", "uk");
        Add("Urdu", "urd", "ur");
        Add("Uzbek", "uzb", "uz");
        Add("Vietnamese", "vie", "vi");
        Add("West Flemish", "vls", "vls");
        Add("Zulu", "zul", "zu");

        _byName = names.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _byIdentifier = identifiers.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _equivalentsByCanonical = equivalents.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public static Definition? FindByName(ReadOnlySpan<char> name) =>
        _byName.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name.Trim(), out var language) ? language : null;

    public static Definition? FindByIdentifier(ReadOnlySpan<char> identifier) =>
        _byIdentifier.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(identifier, out var language)
            ? language
            : null;

    public static string CanonicalizeIdentifier(string identifier)
    {
        var normalized = identifier.Trim().ToLowerInvariant();
        return FindByIdentifier(normalized) is { } language ? GetCanonicalIdentifier(language) : normalized;
    }

    public static IReadOnlyList<string> GetEquivalentIdentifiers(string identifier)
    {
        var canonical = CanonicalizeIdentifier(identifier);
        return _equivalentsByCanonical.TryGetValue(canonical, out var equivalents) ? equivalents : [canonical];
    }

    private static string GetCanonicalIdentifier(Definition language) =>
        language.Tag.Contains('-') ? language.Tag : language.Code;
}
