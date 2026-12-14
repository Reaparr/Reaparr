namespace Reaparr.Domain;

/// <summary>
/// The terminology code doubles as the stream tag when ISO 639-1 has no two-letter equivalent.
/// A distinct bibliographic code is accepted as an alias, never as a separate language.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
internal sealed class Iso639Attribute : Attribute
{
    public Iso639Attribute(string code, string? tag = null, string? bibliographicCode = null)
    {
        Code = code;
        Tag = tag ?? code;
        BibliographicCode = bibliographicCode;
    }

    public string Code { get; }
    public string Tag { get; }
    public string? BibliographicCode { get; }
    public string[] Aliases { get; set; } = [];
    public string? TorznabName { get; set; }
    public bool ExcludeFromTorznab { get; set; }
    public string[] TorznabAliases { get; set; } = [];
}
