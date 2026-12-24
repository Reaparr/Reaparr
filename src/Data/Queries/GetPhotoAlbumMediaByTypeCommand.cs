using FlexQuery.NET;
using FlexQuery.NET.Models.Paging;
using Reaparr.Application.Contracts;
using static Reaparr.Data.MediaByTypeQuerySupport;

namespace Reaparr.Data;

public sealed class GetPhotoAlbumMediaByTypeCommandValidator : AbstractValidator<GetPhotoAlbumMediaByTypeCommand>
{
    public GetPhotoAlbumMediaByTypeCommandValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.Filter)
            .NotNull()
            .ChildRules(filter =>
            {
                filter.RuleFor(x => x.MediaType).Equal(PlexMediaType.PhotoAlbum);
                filter.RuleFor(x => x.ComparisonState).Null().When(x => !x.MediaType.SupportsComparison());
                filter
                    .RuleFor(x => x.ComparisonState)
                    .Must(x =>
                        x
                            is null
                                or PlexMediaComparisonState.NotCompared
                                or PlexMediaComparisonState.Pending
                                or PlexMediaComparisonState.Owned
                                or PlexMediaComparisonState.Missing
                                or PlexMediaComparisonState.Partial
                    )
                    .When(x => x.MediaType == PlexMediaType.MusicArtist);
                filter
                    .RuleFor(x => x.Parameters.Sort)
                    .Must((value, sort) => sort.IsSupportedSort(value.MediaType))
                    .WithMessage("Sort contains an unsupported field.");
            });
    }
}

public sealed class GetPhotoAlbumMediaByTypeCommandHandler
    : ICommandHandler<GetPhotoAlbumMediaByTypeCommand, Result<PagedMediaQueryResult>>
{
    private readonly IReaparrDbContext _dbContext;

    public GetPhotoAlbumMediaByTypeCommandHandler(IReaparrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<Result<PagedMediaQueryResult>> ExecuteAsync(
        GetPhotoAlbumMediaByTypeCommand command,
        CancellationToken ct
    )
    {
        var filter = command.Filter;
        var response = CreateResponse(filter);
        var preparation = await MediaQueryPreparation.PrepareAsync(_dbContext, filter, ct);
        if (preparation.LibraryIds.Count == 0)
            return Result.Ok(response);

        var options = preparation.Options;
        foreach (var sort in options.Sort)
        {
            if (sort.Field == SortType.Title.ToSortValue())
                sort.Field = nameof(PlexPhotoAlbum.Title);
        }

        if (options.Sort.Count == 0)
            options.Sort.Add(new SortNode { Field = nameof(PlexPhotoAlbum.Title), Descending = false });

        options.Sort.Add(new SortNode { Field = nameof(PlexPhotoAlbum.Id), Descending = false });

        var albums = _dbContext
            .PlexPhotoAlbums.ApplyFilter(options)
            .WhereSearchTitleContains(filter.SearchTerms);
        var albumQuery = albums
            .Select(x => new
            {
                Album = x,
                x.Id,
                x.Title,
                x.SearchTitle,
                x.AddedAt,
                x.UpdatedAt,
                Duration = x.Memberships.Sum(edge => edge.PlexPhotoMediaData!.Duration ?? 0),
                MediaSize = x.Memberships.Sum(edge => edge.PlexPhotoMediaData!.Size),
            })
            .ApplySort(options)
            .Select(x => x.Album);

        response.TotalCount = await albums.CountAsync(ct);
        response.MediaSize = await _dbContext
            .PlexPhotoMediaData.Where(file =>
                file.AlbumMemberships.Any(edge => albums.Any(album => album.Id == edge.PlexPhotoAlbumId))
            )
            .SumAsync(file => file.Size, ct);
        response.TotalMediaSize = response.MediaSize;

        var sortType = options.Sort[0].Field.ToSortType();
        var materialized = await albumQuery.ProjectNavigationIndexRows().ToListAsync(ct);
        response.NavigationIndexes = MediaNavigationIndexBuilder.Build(materialized, sortType);
        response.Items = await albumQuery.ApplyPaging(options).ProjectToMediaSlimDTO().ToListAsync(ct);
        await MediaQueryResponse.CompleteAsync(
            _dbContext,
            response,
            filter,
            preparation.LibraryIds,
            preparation.HasUserFilters,
            ct
        );
        return Result.Ok(response);
    }
}
