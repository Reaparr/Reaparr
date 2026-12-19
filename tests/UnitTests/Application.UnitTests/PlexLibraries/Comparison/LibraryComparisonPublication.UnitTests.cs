using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Reaparr.Data;

namespace Reaparr.Application.UnitTests;

public class LibraryComparisonPublicationUnitTests : BaseUnitTest
{
    [Test]
    [Arguments(PlexMediaType.Movie, "content")]
    [Arguments(PlexMediaType.Movie, "refresh")]
    [Arguments(PlexMediaType.Movie, "processing")]
    [Arguments(PlexMediaType.Movie, "ownership")]
    [Arguments(PlexMediaType.TvShow, "content")]
    [Arguments(PlexMediaType.TvShow, "refresh")]
    [Arguments(PlexMediaType.TvShow, "processing")]
    [Arguments(PlexMediaType.TvShow, "ownership")]
    [Arguments(PlexMediaType.MusicArtist, "refresh")]
    [Arguments(PlexMediaType.MusicArtist, "processing")]
    public async Task ShouldCancelWithoutReplacingPreviousScope_WhenPairChangesDuringMatching(
        PlexMediaType type,
        string change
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
        await AddCurrentScopeAsync(remote, owned);
        var previous = await db.PlexComparisonScopes.SingleAsync(CancellationToken);
        var options = new DbContextOptionsBuilder<ReaparrDbContext>();
        options.ConfigureSqlite(db.DatabaseName, SqliteOpenMode.Memory);
        options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        options.AddInterceptors(
            new BeforePublication(async ct =>
            {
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
                else
                    await db
                        .PlexLibraries.Where(x => x.Id == owned.Id)
                        .ExecuteUpdateAsync(x => x.SetProperty(y => y.SyncedAt, DateTime.UnixEpoch.AddDays(1)), ct);
            })
        );
        await using var writer = new ReaparrDbContext(
            options.Options,
            Log,
            Mock.Container.Resolve<IPathProvider>(),
            Mock.Container.Resolve<IAppRuntimeInfo>(),
            db.DatabaseName
        );
        var telemetry = Mock.Mock<ITelemetry>().Object;

        // Act
        var result = type switch
        {
            PlexMediaType.Movie => await new CompareMoviePlexLibraryCommandHandler(Log, writer, telemetry).ExecuteAsync(
                new CompareMoviePlexLibraryCommand(owned.Id, remote.Id),
                CancellationToken
            ),
            PlexMediaType.TvShow => await new CompareTvShowPlexLibraryCommandHandler(
                Log,
                writer,
                telemetry
            ).ExecuteAsync(new CompareTvShowPlexLibraryCommand(owned.Id, remote.Id), CancellationToken),
            _ => await new CompareMusicPlexLibraryCommandHandler(writer, Log, telemetry).ExecuteAsync(
                new CompareMusicPlexLibraryCommand(owned.Id, remote.Id),
                CancellationToken
            ),
        };

        // Assert
        result.IsCancelled.ShouldBeTrue(result.ToString());
        var scope = await db.PlexComparisonScopes.AsNoTracking().SingleAsync(CancellationToken);
        (scope.Id, scope.CompletedAt).ShouldBe((previous.Id, previous.CompletedAt));
    }

    private sealed class BeforePublication(Func<CancellationToken, Task> change) : DbTransactionInterceptor
    {
        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            await change(cancellationToken);
            return result;
        }
    }
}
