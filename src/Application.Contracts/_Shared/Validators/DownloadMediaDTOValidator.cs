namespace Reaparr.Application.Contracts;

public class DownloadMediaDTOValidator : AbstractValidator<DownloadMediaDTO>
{
    public DownloadMediaDTOValidator()
    {
        RuleFor(x => x.PlexServerId)
            .GreaterThan(0)
            .WithMessage($"Every entry should have a valid {nameof(DownloadMediaDTO.PlexServerId)} set");

        RuleFor(x => x.PlexLibraryId)
            .GreaterThan(0)
            .WithMessage($"Every entry should have a valid {nameof(DownloadMediaDTO.PlexLibraryId)} set");

        RuleFor(x => x.MediaIds).NotEmpty();
        When(
            x => !x.Type.IsPhotoType(),
            () =>
            {
                RuleFor(x => x.Qualities).NotNull();
                RuleForEach(x => x.Qualities).NotNull();
            }
        );
        RuleFor(x => x.Type)
            .Must(x =>
            {
                switch (x)
                {
                    case PlexMediaType.Movie:
                    case PlexMediaType.TvShow:
                    case PlexMediaType.Season:
                    case PlexMediaType.Episode:
                    case PlexMediaType.PhotoAlbum:
                    case PlexMediaType.PhotoImage:
                    case PlexMediaType.MusicArtist:
                    case PlexMediaType.MusicAlbum:
                    case PlexMediaType.MusicTrack:
                    case PlexMediaType.OtherVideos:
                        return true;
                    default:
                        return false;
                }
            });
        RuleFor(x => x.SelectionKind)
            .Must(
                (dto, selectionKind) =>
                    dto.Type switch
                    {
                        PlexMediaType.PhotoAlbum => selectionKind == PhotoItemKind.Album,
                        PlexMediaType.PhotoImage => selectionKind is PhotoItemKind.Asset or PhotoItemKind.Folder,
                        _ => selectionKind is null,
                    }
            )
            .WithMessage(
                "Photo album selections must use Album, photo image selections must use Asset or Folder, and non-photo selections must omit SelectionKind."
            );
    }
}
