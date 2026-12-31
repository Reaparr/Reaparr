namespace Reaparr.PlexApi.Contracts;

public sealed record GetMediaInspectionCommand(
    int PlexServerId,
    int PlexLibraryId,
    string LibrarySectionKey,
    int[] RatingKeys,
    bool IncludeStreams
) : ICommand<Result<MediaInspection>>
{
    public const int MaxBatchSize = 25;
}

public sealed record MediaInspection(
    PlexMediaEnrichmentDTO? Title,
    Dictionary<int, List<PlexMediaFileInfoDTO>> FilesByRatingKey
);

public sealed class GetMediaInspectionCommandValidator : AbstractValidator<GetMediaInspectionCommand>
{
    public GetMediaInspectionCommandValidator()
    {
        RuleFor(x => x.PlexServerId).GreaterThan(0);
        RuleFor(x => x.PlexLibraryId).GreaterThan(0);
        RuleFor(x => x.LibrarySectionKey).NotEmpty();
        RuleFor(x => x.RatingKeys)
            .Must(
                (command, keys) =>
                    keys is { Length: > 0 }
                    && keys.Length <= (command.IncludeStreams ? GetMediaInspectionCommand.MaxBatchSize : 1)
            );
        RuleForEach(x => x.RatingKeys).GreaterThan(0);
    }
}
