using System.Collections.Frozen;
using System.Reflection;

namespace Reaparr.Domain;

public static class StreamLanguageMapper
{
    public sealed record Definition(StreamLanguageCode Language, string Code, string Tag)
    {
        public string Name => Language.ToString();
        internal string? TorznabName { get; init; }
        internal FrozenDictionary<string, string>? RegionalNames { get; init; }
    }

    private static readonly FrozenDictionary<StreamLanguageCode, Definition> _byLanguage;

    private static readonly FrozenDictionary<string, Definition> _byName;
    private static readonly FrozenDictionary<string, Definition> _byIdentifier;
    private static readonly FrozenDictionary<string, Definition> _torznabAliases;
    private static readonly FrozenDictionary<string, string[]> _equivalentsByCanonical;
    private static readonly string[] _regionalIdentifiers;

    static StreamLanguageMapper()
    {
        var languages = new Dictionary<StreamLanguageCode, Definition>();
        var names = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        var identifiers = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        var torznabAliases = new Dictionary<string, Definition>(StringComparer.Ordinal);
        var equivalents = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var field in typeof(StreamLanguageCode).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var identity = (StreamLanguageCode)field.GetValue(null)!;
            var iso = field.GetCustomAttribute<Iso639Attribute>()
                ?? throw new InvalidOperationException($"Missing ISO 639 metadata for {field.Name}.");
            var regions = field.GetCustomAttributes<StreamLanguageRegionAttribute>();
            Dictionary<string, string>? regionalNames = null;
            foreach (var region in regions)
            {
                // Additional countries share a Torznab label, not a media filter identifier.
                regionalNames ??= new Dictionary<string, string>(StringComparer.Ordinal);
                regionalNames.Add(region.Tag[(region.Tag.IndexOf('-') + 1)..], region.TorznabName);
                foreach (var country in region.AdditionalRegions)
                    regionalNames.Add(country, region.TorznabName);

                var variant = new Definition(identity, iso.Code, region.Tag) { TorznabName = region.TorznabName };
                names.Add(region.TorznabName, variant);
                names.Add(region.AlternateName, variant);
                identifiers.Add(region.Tag, variant);
                equivalents.Add(region.Tag, [region.Tag]);
            }

            var language = new Definition(identity, iso.Code, iso.Tag)
            {
                TorznabName = iso.ExcludeFromTorznab ? null : iso.TorznabName ?? field.Name,
                RegionalNames = regionalNames?.ToFrozenDictionary(StringComparer.Ordinal),
            };
            foreach (var aliasName in iso.TorznabAliases)
                torznabAliases.Add(aliasName, language);
            languages.Add(identity, language);
            names.Add(field.Name, language);
            foreach (var name in iso.Aliases)
                names.Add(name, language);
            identifiers.Add(iso.Code, language);
            if (iso.Tag != iso.Code)
                identifiers.Add(iso.Tag, language);
            if (iso.BibliographicCode is { } alias)
                identifiers.Add(alias, language);

            equivalents.Add(
                iso.Code,
                iso.BibliographicCode is { } alternate ? [iso.Code, iso.Tag, alternate]
                    : iso.Tag != iso.Code ? [iso.Code, iso.Tag]
                    : [iso.Code]
            );
        }

        _torznabAliases = torznabAliases.ToFrozenDictionary(StringComparer.Ordinal);

        _byLanguage = languages.ToFrozenDictionary();

        _byName = names.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _byIdentifier = identifiers.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _equivalentsByCanonical = equivalents.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _regionalIdentifiers = identifiers
            .Values.Where(language => language.Tag.Contains('-'))
            .Select(language => language.Tag)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string ToCode(this StreamLanguageCode language) => _byLanguage[language].Code;

    public static Definition? FindByName(ReadOnlySpan<char> name) =>
        _byName.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name.Trim(), out var language) ? language : null;

    public static Definition? FindByIdentifier(ReadOnlySpan<char> identifier) =>
        _byIdentifier.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(identifier, out var language)
            ? language
            : null;

    public static string? LanguageName(string? tag, string? code, string? name = null)
    {
        static string? KnownName(Definition? language) =>
            language is { Language: not StreamLanguageCode.Undetermined } ? language.Name : null;

        return KnownName(FindByIdentifier(tag)) ?? KnownName(FindByIdentifier(code)) ?? KnownName(FindByName(name));
    }

    public static string? GetTorznabName(
        ReadOnlySpan<char> identifier,
        ReadOnlySpan<char> primary = default,
        ReadOnlySpan<char> region = default
    )
    {
        if (identifier.IsEmpty)
            return null;

        if (!_torznabAliases.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(identifier, out var language))
            language = FindByIdentifier(identifier) ?? FindByName(identifier);

        if (
            language?.RegionalNames is { } names
            && !region.IsEmpty
            && (primary.SequenceEqual(language.Tag) || primary.SequenceEqual(language.Code))
            && names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(region, out var regionalName)
        )
            return regionalName;

        return language?.TorznabName;
    }

    public static IReadOnlyList<string> GetRegionalIdentifiers() => _regionalIdentifiers;

    public static string GetFilterIdentifier(string code, string tag) =>
        _regionalIdentifiers.Contains(tag, StringComparer.OrdinalIgnoreCase)
        || code == ""
        || code == StreamLanguageCode.Undetermined.ToCode()
            ? tag
            : code;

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
