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
        result.IsCancelled.ShouldBeTrue(result.ToString());
        var scope = await db.PlexComparisonScopes.AsNoTracking().SingleAsync(CancellationToken);
        (scope.Id, scope.CompletedAt).ShouldBe((previous.Id, previous.CompletedAt));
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
    public Task ShouldCancelWithoutReplacingPreviousScope_WhenMusicPairChangesDuringMatching(string change) =>
        VerifyCancelsWithoutReplacingPreviousScopeAsync(PlexMediaType.MusicArtist, change, static (ownedId, remoteId) =>
            new CompareMusicPlexLibraryCommand(ownedId, remoteId)
        );
}
