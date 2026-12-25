using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public abstract class LibraryComparisonPublicationUnitTestsBase<TCommand> : BaseCommandUnitTest<TCommand>
    where TCommand : class
{
    protected async Task VerifyCancelsWithoutReplacingPreviousScopeAsync(
        PlexMediaType type,
        string change,
        Func<int, int, TCommand> createCommand
    )
    {
        // Arrange
        await SetupDatabase(62711, config =>
        {
            config.PlexServerCount = 2;
            config.PlexAccountCount = 1;
            config.PlexMovieLibraryCount = type == PlexMediaType.Movie ? 1 : 0;
            config.PlexTvShowLibraryCount = type == PlexMediaType.TvShow ? 1 : 0;
            config.PlexMusicLibraryCount = type == PlexMediaType.MusicArtist ? 1 : 0;
            config.MovieCount = config.PlexMovieLibraryCount;
            config.TvShowCount = config.PlexTvShowLibraryCount;
            config.MusicArtistCount = config.PlexMusicLibraryCount;
        });
        var db = IDbContext;
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var remote = libraries[0];
        var owned = libraries[1];
        await SetOwnedOverrideAsync(remote.PlexServerId, false);
        await SetOwnedOverrideAsync(owned.PlexServerId, true);
        await db.PlexLibraries.ExecuteUpdateAsync(
            x =>
                x.SetProperty(y => y.Outdated, false)
                    .SetProperty(y => y.SyncedAt, DateTime.UnixEpoch)
                    .SetProperty(y => y.SyncedContentChangedAt, y => y.ContentChangedAt),
            CancellationToken
        );
        if (type == PlexMediaType.Movie)
            await db.PlexMovies.ExecuteUpdateAsync(x => x.SetProperty(m => m.Guid_TMDB, 4242), CancellationToken);
        else if (type == PlexMediaType.TvShow)
            await db.PlexTvShows.ExecuteUpdateAsync(x => x.SetProperty(m => m.Guid_TMDB, 4242), CancellationToken);
        else
            await db.PlexMusicArtists.ExecuteUpdateAsync(
                x =>
                    x.SetProperty(m => m.PlexApiIdentityId, (string?)null)
                        .SetProperty(m => m.MusicBrainzArtistId, "00000000-0000-0000-0000-000000000201"),
                CancellationToken
            );

        var initial = await TestHandlerExecuteAsync(createCommand(owned.Id, remote.Id));
        initial.IsSuccess.ShouldBeTrue(initial.ToString());
        initial.Errors.Count.ShouldBe(0);
        var previous = await db.PlexComparisonScopes.SingleAsync(CancellationToken);
        (previous.RemotePlexLibraryId, previous.OwnedPlexLibraryId, previous.MediaType).ShouldBe(
            (remote.Id, owned.Id, type)
        );
        var hits = type switch
        {
            PlexMediaType.Movie => db.PlexMovieComparisons.Select(x => new
            {
                x.Id,
                x.RemotePlexLibraryId,
                x.OwnedPlexLibraryId,
                x.RemotePlexMediaId,
                x.OwnedPlexMediaId,
                x.MatchType,
                x.ComparedAt,
            }),
            PlexMediaType.TvShow => db.PlexTvShowComparisons.Select(x => new
            {
                x.Id,
                x.RemotePlexLibraryId,
                x.OwnedPlexLibraryId,
                x.RemotePlexMediaId,
                x.OwnedPlexMediaId,
                x.MatchType,
                x.ComparedAt,
            }),
            _ => db.PlexMusicArtistComparisons.Select(x => new
            {
                x.Id,
                x.RemotePlexLibraryId,
                x.OwnedPlexLibraryId,
                x.RemotePlexMediaId,
                x.OwnedPlexMediaId,
                x.MatchType,
                x.ComparedAt,
            }),
        };
        var previousHit = await hits.SingleAsync(CancellationToken);
        (previousHit.RemotePlexLibraryId, previousHit.OwnedPlexLibraryId, previousHit.ComparedAt).ShouldBe(
            (remote.Id, owned.Id, previous.CompletedAt)
        );
        var publications = 0;
        var options = new DbContextOptionsBuilder<ReaparrDbContext>();
        options.ConfigureSqlite(db.DatabaseName, SqliteOpenMode.Memory);
        options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        options.AddInterceptors(
            new BeforePublication(async ct =>
            {
                publications++;
                if (change == "processing")
                {
                    db.LibrarySyncJobQueues.Add(
                        new LibrarySyncJobQueue
                        {
                            PlexLibraryId = remote.Id,
                            PlexServerId = remote.PlexServerId,
                            Priority = 1,
                            Status = LibrarySyncJobStatus.Processing,
                            CreatedAt = DateTime.UnixEpoch,
                        }
                    );
                    await db.SaveChangesAsync(ct);
                }
                else if (change == "content")
                    await SetLibraryContentChangedAtAsync(remote.Id, remote.ContentChangedAt + 1);
                else if (change == "ownership")
                    await SetOwnedOverrideAsync(remote.PlexServerId, true);
                else if (change == "owned-role")
                    await SetOwnedOverrideAsync(owned.PlexServerId, false);
                else if (change == "disabled")
                    await db
                        .PlexLibraries.Where(x => x.Id == owned.Id)
                        .ExecuteUpdateAsync(x => x.SetProperty(y => y.IsEnabled, false), ct);
                else if (change == "refresh")
                    await db
                        .PlexLibraries.Where(x => x.Id == owned.Id)
                        .ExecuteUpdateAsync(x => x.SetProperty(y => y.SyncedAt, DateTime.UnixEpoch.AddDays(1)), ct);
                else
                    throw new ArgumentOutOfRangeException(nameof(change));
            })
        );
        SetupDependencies(builder =>
            builder
                .Register<IReaparrDbContext>(ctx => new ReaparrDbContext(
                    options.Options,
                    Log,
                    ctx.Resolve<IPathProvider>(),
                    ctx.Resolve<IAppRuntimeInfo>(),
                    db.DatabaseName
                ))
                .SingleInstance()
        );

        // Act
        var result = await TestHandlerExecuteAsync(createCommand(owned.Id, remote.Id));

        // Assert
        publications.ShouldBe(1);
        result.IsCancelled.ShouldBeTrue(result.ToString());
        result.Errors.Count.ShouldBe(1);
        var scope = await db.PlexComparisonScopes.SingleAsync(CancellationToken);
        (scope.Id, scope.CompletedAt).ShouldBe((previous.Id, previous.CompletedAt));
        (scope.RemotePlexLibraryId, scope.OwnedPlexLibraryId, scope.MediaType).ShouldBe((remote.Id, owned.Id, type));
        (await hits.SingleAsync(CancellationToken)).ShouldBe(previousHit);
    }

    private sealed class BeforePublication : DbTransactionInterceptor
    {
        private readonly Func<CancellationToken, Task> _change;

        public BeforePublication(Func<CancellationToken, Task> change)
        {
            _change = change;
        }

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            await _change(cancellationToken);
            return result;
        }
    }
}

public class MovieLibraryComparisonPublicationUnitTests
    : LibraryComparisonPublicationUnitTestsBase<CompareMoviePlexLibraryCommand>
{
    [Test]
    [Arguments("content")]
    [Arguments("refresh")]
    [Arguments("processing")]
    [Arguments("ownership")]
    [Arguments("owned-role")]
    [Arguments("disabled")]
    public Task ShouldCancelWithoutReplacingPreviousScope_WhenMoviePairChangesDuringMatching(string change) =>
        VerifyCancelsWithoutReplacingPreviousScopeAsync(PlexMediaType.Movie, change, static (ownedId, remoteId) =>
            new CompareMoviePlexLibraryCommand(ownedId, remoteId)
        );
}

public class TvShowLibraryComparisonPublicationUnitTests
    : LibraryComparisonPublicationUnitTestsBase<CompareTvShowPlexLibraryCommand>
{
    [Test]
    [Arguments("content")]
    [Arguments("refresh")]
    [Arguments("processing")]
    [Arguments("ownership")]
    [Arguments("owned-role")]
    [Arguments("disabled")]
    public Task ShouldCancelWithoutReplacingPreviousScope_WhenTvShowPairChangesDuringMatching(string change) =>
        VerifyCancelsWithoutReplacingPreviousScopeAsync(PlexMediaType.TvShow, change, static (ownedId, remoteId) =>
            new CompareTvShowPlexLibraryCommand(ownedId, remoteId)
        );
}

public class MusicLibraryComparisonPublicationUnitTests
    : LibraryComparisonPublicationUnitTestsBase<CompareMusicPlexLibraryCommand>
{
    [Test]
    [Arguments("refresh")]
    [Arguments("processing")]
    [Arguments("content")]
    [Arguments("ownership")]
    [Arguments("owned-role")]
    [Arguments("disabled")]
    public Task ShouldCancelWithoutReplacingPreviousScope_WhenMusicPairChangesDuringMatching(string change) =>
        VerifyCancelsWithoutReplacingPreviousScopeAsync(PlexMediaType.MusicArtist, change, static (ownedId, remoteId) =>
            new CompareMusicPlexLibraryCommand(ownedId, remoteId)
        );
}
