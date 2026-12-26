namespace Reaparr.PlexApi.Contracts;

public record TranscodeDecisionRequest(int PlexApiRatingKey, long PlexApiMediaId, long PlexApiPartId)
{
    public TranscodeDecisionRequest(DownloadTaskFileBase file)
        : this(file.PlexApiRatingKey, file.PlexApiMediaId, file.PlexApiPartId) { }

    public string MetaDataPath => $"/library/metadata/{PlexApiRatingKey}";
}
