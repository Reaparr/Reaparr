namespace Reaparr.Domain;

[AttributeUsage(AttributeTargets.Field, AllowMultiple = true)]
internal sealed class StreamLanguageRegionAttribute : Attribute
{
    public StreamLanguageRegionAttribute(
        string tag,
        string torznabName,
        string alternateName,
        params string[] additionalRegions
    )
    {
        Tag = tag;
        TorznabName = torznabName;
        AlternateName = alternateName;
        AdditionalRegions = additionalRegions;
    }

    public string Tag { get; }
    public string TorznabName { get; }
    public string AlternateName { get; }
    public string[] AdditionalRegions { get; }
}
