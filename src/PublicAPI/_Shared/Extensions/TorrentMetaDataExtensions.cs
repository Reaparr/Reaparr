namespace Reaparr.PublicAPI;

public static class TorrentMetaDataExtensions
{
    private static readonly ILogger _log = LogFactory.Create(typeof(TorrentMetaDataExtensions));

    public static TorrentMetadataDTO ToTorrentMetadataDTO(this BencodeNET.Objects.BDictionary dictionary) =>
        new()
        {
            Type = dictionary.GetEnumValue<PlexMediaType>(nameof(TorrentMetadataDTO.Type)),
            MediaId = dictionary.GetIntValue(nameof(TorrentMetadataDTO.MediaId)),
            DataId = dictionary.GetIntValue(nameof(TorrentMetadataDTO.DataId)),
            PartId = dictionary.GetIntValue(nameof(TorrentMetadataDTO.PartId)),
            PlexApiPartId = dictionary.GetLongValue(nameof(TorrentMetadataDTO.PlexApiPartId)),
            VideoQuality = dictionary.GetEnumValue<VideoQuality>(nameof(TorrentMetadataDTO.VideoQuality)),
            LibraryId = dictionary.GetIntValue(nameof(TorrentMetadataDTO.LibraryId)),
            ServerId = dictionary.GetIntValue(nameof(TorrentMetadataDTO.ServerId)),
        };

    private static int GetIntValue(this BencodeNET.Objects.BDictionary dictionary, string key)
    {
        if (dictionary.TryGetValue(key, out var value) && int.TryParse(value.ToString(), out var intValue))
            return intValue;

        _log.Here().Warning("Failed to parse integer value for key '{Key}' from BDictionary", key);
        return -1;
    }

    private static long GetLongValue(this BencodeNET.Objects.BDictionary dictionary, string key)
    {
        if (dictionary.TryGetValue(key, out var value) && long.TryParse(value.ToString(), out var longValue))
            return longValue;

        _log.Here().Warning("Failed to parse 64-bit integer value for key '{Key}' from BDictionary", key);
        return -1;
    }

    private static TEnum GetEnumValue<TEnum>(this BencodeNET.Objects.BDictionary dictionary, string key)
        where TEnum : struct
    {
        if (dictionary.TryGetValue(key, out var value) && Enum.TryParse<TEnum>(value.ToString(), out var enumValue))
            return enumValue;

        _log.Here().Warning("Failed to parse enum value for key '{Key}' from BDictionary", key);
        return default;
    }
}
