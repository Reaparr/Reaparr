namespace Reaparr.Application;

public record AddOrUpdatePlexLibrariesCommand : ICommand<Result<List<PlexLibraryAccessRapport>>>
{
    public required int PlexAccountId { get; init; }

    public required Dictionary<int, List<PlexLibrary>> SuccessfulServerLibraries { get; init; }

    public bool DeferLibrarySync { get; init; }
}

public class AddOrUpdatePlexLibrariesValidator : AbstractValidator<AddOrUpdatePlexLibrariesCommand>
{
    public AddOrUpdatePlexLibrariesValidator()
    {
        RuleFor(x => x.PlexAccountId).GreaterThan(0);
        RuleFor(x => x.SuccessfulServerLibraries).NotNull();
        RuleForEach(x => x.SuccessfulServerLibraries.Values.SelectMany(libraries => libraries))
            .ChildRules(library =>
            {
                library.RuleFor(x => x.PlexServerId).GreaterThan(0);
                library.RuleFor(x => x.Title).NotEmpty();
                library.RuleFor(x => x.Uuid).NotEmpty();
            })
            .OverridePropertyName(nameof(AddOrUpdatePlexLibrariesCommand.SuccessfulServerLibraries));
    }
}

public class AddOrUpdatePlexLibrariesCommandHandler
    : ICommandHandler<AddOrUpdatePlexLibrariesCommand, Result<List<PlexLibraryAccessRapport>>>
{
    private readonly ILogger _log;
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;
    private readonly INotificationIntegration _notifications;

    public AddOrUpdatePlexLibrariesCommandHandler(
        ILogger log,
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry,
        INotificationIntegration notifications
    )
    {
        _log = log.ForContext<AddOrUpdatePlexLibrariesCommandHandler>();
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
        _notifications = notifications;
    }

    public async Task<Result<List<PlexLibraryAccessRapport>>> ExecuteAsync(
        AddOrUpdatePlexLibrariesCommand command,
        CancellationToken cancellationToken
    )
    {
        List<PlexLibraryAccessRapport> rapportList = [];
        List<PlexLibrary> newPlexLibraries = [];
        HashSet<int> changedPlexLibraryIds = [];
        HashSet<int> grantedIds = [];
        var refreshRunId = Guid.NewGuid();
        List<IError> syncErrors = [];
        var syncCancelled = false;

        var plexAccountId = command.PlexAccountId;

        var plexAccount = await _dbContext.PlexAccounts.GetAsync(plexAccountId, cancellationToken);

        if (plexAccount is null)
            return ResultExtensions.IsNull(nameof(plexAccount));

        var plexServerLibrariesDict = command.SuccessfulServerLibraries.ToDictionary(
            x => x.Key,
            x => x.Value.GroupBy(library => library.Uuid).Select(group => group.Last()).ToList()
        );
        var existingLibraries = await LoadExistingLibrariesAsync(plexServerLibrariesDict, cancellationToken);

        foreach (var (_, incomingPlexLibraries) in plexServerLibrariesDict)
        {
            foreach (var incomingPlexLibrary in incomingPlexLibraries)
            {
                if (
                    !existingLibraries.TryGetValue(
                        (incomingPlexLibrary.PlexServerId, incomingPlexLibrary.Uuid),
                        out var plexLibraryDb
                    )
                )
                {
                    _log.Here()
                        .Verbose("Adding PlexLibrary {PlexLibraryName} to the database", incomingPlexLibrary.Title);
                    await _dbContext.PlexLibraries.AddAsync(incomingPlexLibrary, cancellationToken);
                    newPlexLibraries.Add(incomingPlexLibrary);
                }
                else
                {
                    _log.Here()
                        .Verbose(
                            "Updating PlexLibrary {PlexLibraryName} with id: {PlexLibraryId} in the database",
                            incomingPlexLibrary.Title,
                            plexLibraryDb.Id
                        );

                    incomingPlexLibrary.Id = plexLibraryDb.Id;

                    plexLibraryDb.Title = incomingPlexLibrary.Title;
                    plexLibraryDb.Key = incomingPlexLibrary.Key;
                    plexLibraryDb.CreatedAt = incomingPlexLibrary.CreatedAt;
                    plexLibraryDb.UpdatedAt = incomingPlexLibrary.UpdatedAt;

                    plexLibraryDb.ScannedAt = incomingPlexLibrary.ScannedAt;
                    plexLibraryDb.ContentChangedAt = incomingPlexLibrary.ContentChangedAt;
                    plexLibraryDb.Uuid = incomingPlexLibrary.Uuid;
                    plexLibraryDb.Language = incomingPlexLibrary.Language;
                    // Rewrite legacy aliases through the converter even when the enum value is unchanged.
                    _dbContext.Entry(plexLibraryDb).Property(nameof(PlexLibrary.Type)).IsModified = true;

                    var contentChangedAfterLastSync =
                        incomingPlexLibrary.ContentChangedAt != plexLibraryDb.SyncedContentChangedAt;
                    plexLibraryDb.Outdated |= contentChangedAfterLastSync;
                    if (contentChangedAfterLastSync && !command.DeferLibrarySync)
                        changedPlexLibraryIds.Add(plexLibraryDb.Id);
                }
            }

            // NOTE: We don't delete libraries here, access can be temporarily suspended due to missing PlexServer access or offline.
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        foreach (var library in newPlexLibraries)
            await _notifications.TrackPlexLibraryDiscoveredAsync(library.Id);

        // Add or update the PlexAccount, PlexServer and PlexLibrary relationships
        _log.Here()
            .Information(
                "Adding, updating or removing the PlexAccount: {PlexAccountDisplayName} association with PlexLibraries now",
                plexAccount.DisplayName
            );

        // When a server is owned by an account, then mark all libraries as owned as well
        var ownedServerIds = await _dbContext
            .PlexAccountServers.Where(x => x.PlexAccountId == plexAccountId && x.IsServerOwned)
            .Select(x => x.PlexServerId)
            .ToHashSetAsync(cancellationToken);

        foreach (var (plexServerId, incomingPlexLibraries) in plexServerLibrariesDict)
        {
            var currentPlexLibraryAccessList = await _dbContext
                .PlexAccountLibraries.Where(x => x.PlexAccountId == plexAccountId && x.PlexServerId == plexServerId)
                .ToListAsync(cancellationToken);

            var plexServerName = await _dbContext.GetPlexServerNameById(plexServerId);
            var rapport = FindOrCreate(rapportList, plexServerId, plexAccount.DisplayName, plexServerName);

            foreach (var incomingPlexLibrary in incomingPlexLibraries)
            {
                var plexLibraryId = incomingPlexLibrary.Id;

                // Check if this PlexAccount has been associated with the PlexLibrary already
                var hasAccess = currentPlexLibraryAccessList.Any(x =>
                    x.PlexAccountId == plexAccountId
                    && x.PlexLibraryId == plexLibraryId
                    && x.PlexServerId == incomingPlexLibrary.PlexServerId
                );

                if (!hasAccess)
                {
                    // Add entry
                    _log.Here()
                        .Verbose(
                            "PlexAccount: {PlexAccountDisplayName} does not have an association with PlexLibrary: {PlexLibraryName} of PlexServer: {PlexServerName} creating one with the authentication token now",
                            plexAccount.DisplayName,
                            incomingPlexLibrary.Name,
                            plexServerName
                        );

                    await _dbContext.PlexAccountLibraries.AddAsync(
                        new PlexAccountLibrary
                        {
                            PlexAccountId = plexAccountId,
                            PlexLibraryId = plexLibraryId,
                            PlexServerId = incomingPlexLibrary.PlexServerId,
                            IsLibraryOwned = ownedServerIds.Contains(incomingPlexLibrary.PlexServerId),
                        },
                        cancellationToken
                    );

                    rapport.AddGranted(plexLibraryId, incomingPlexLibrary.Name);
                    grantedIds.Add(plexLibraryId);
                }
                else
                {
                    _log.Here()
                        .Verbose(
                            "PlexAccount: {PlexAccountDisplayName} already has an association with PlexLibrary: {PlexLibraryName} of PlexServer: {PlexServerName} skipping for now",
                            plexAccount.DisplayName,
                            incomingPlexLibrary.Name,
                            plexServerName
                        );

                    rapport.AddUpdated(plexLibraryId, incomingPlexLibrary.Name);
                }
            }

            // Determine if PlexAccount lost access
            var lostLibraryIds = currentPlexLibraryAccessList
                .Select(x => x.PlexLibraryId)
                .Except(incomingPlexLibraries.Select(x => x.Id))
                .ToList();

            if (lostLibraryIds.Any())
            {
                var deletedLibraryIds = new List<int>();
                foreach (var lostLibraryId in lostLibraryIds)
                {
                    // The exact primary-key-scoped delete identifies which concurrent reconciler won this revocation.
                    var deletedCount = await _dbContext
                        .PlexAccountLibraries.Where(x =>
                            x.PlexAccountId == plexAccountId
                            && x.PlexServerId == plexServerId
                            && x.PlexLibraryId == lostLibraryId
                        )
                        .ExecuteDeleteAsync(cancellationToken);
                    if (deletedCount > 0)
                        deletedLibraryIds.Add(lostLibraryId);
                }

                if (deletedLibraryIds.Count == 0)
                    continue;

                // Read titles even for disabled libraries, but keep jobs only for grants that can still sync.
                var syncable = _dbContext.PlexLibraries.WhereCanSync(_dbContext);
                var revoked = await _dbContext
                    .PlexLibraries.IgnoreIsEnabledFilter()
                    .Where(x => deletedLibraryIds.Contains(x.Id))
                    .Select(x => new
                    {
                        x.Id,
                        x.Title,
                        CanSync = syncable.Any(library => library.Id == x.Id),
                    })
                    .ToDictionaryAsync(x => x.Id, cancellationToken);
                foreach (var lostLibraryId in deletedLibraryIds)
                {
                    var library = revoked.GetValueOrDefault(lostLibraryId);
                    rapport.AddRevoked(lostLibraryId, library?.Title ?? "Library Name Not Found");
                    if (library?.CanSync == true)
                        continue;

                    var cancelResult = await _commandExecutor.Send(
                        new CancelLibrarySyncJobCommand(lostLibraryId),
                        cancellationToken
                    );
                    if (cancelResult.IsCancelledOrFailed)
                    {
                        syncErrors.AddRange(cancelResult.Errors);
                        syncCancelled |= cancelResult.IsCancelled;
                    }
                }
            }
        }

        // Cancellation failed after the access links were deleted. Finish the revocation bookkeeping before returning it.
        using var cleanup = syncErrors.Count > 0 ? new CancellationTokenSource(TimeSpan.FromSeconds(10)) : null;
        var bookkeepingToken = cleanup?.Token ?? cancellationToken;

        await AddHistoryEventsAsync(rapportList, plexAccount, refreshRunId, bookkeepingToken);

        if (command.DeferLibrarySync && grantedIds.Count > 0 && existingLibraries.Count > 0)
        {
            // A later server can cancel the check before admission. Commit the intent with the grant.
            var saveResult = await _dbContext.ExecuteTransactionOnceAsync(
                async (db, ct) =>
                {
                    await db.SaveChangesAsync(ct);
                    await db
                        .LibrarySyncJobQueues.Where(x =>
                            x.Status == LibrarySyncJobStatus.Cancelled && grantedIds.Contains(x.PlexLibraryId)
                        )
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.ResumePending, true), ct);
                },
                bookkeepingToken
            );
            if (saveResult.IsCancelledOrFailed)
                return saveResult.LogIfFailed().ToResult<List<PlexLibraryAccessRapport>>();
        }
        else
            await _dbContext.SaveChangesAsync(bookkeepingToken);

        _telemetry.LibraryAccessChanged(plexAccountId, refreshRunId, rapportList);

        foreach (var rapport in rapportList)
            // ReSharper disable once TemplateIsNotCompileTimeConstantProblem
            _log.Here().InformationMsg(rapport.ToString());

        var newLibraryIds = newPlexLibraries.Select(x => x.Id).ToHashSet();
        // The deleted links cannot be rediscovered if the caller cancels the pending-sync read.
        var comparisons = await ReconcileComparisonsAsync(rapportList, newLibraryIds, bookkeepingToken);
        // A failed interruption for a revoked library must not strand unrelated restored grants.
        var canQueueSync = !syncCancelled && (cleanup is null || !cancellationToken.IsCancellationRequested);
        if (!command.DeferLibrarySync && canQueueSync)
        {
            if (existingLibraries.Count > 0)
            {
                var refreshedIds = rapportList
                    .SelectMany(x => x.Data)
                    .Where(x => x.State != PlexAccessState.Revoked)
                    .Select(x => x.PlexLibraryId)
                    .ToList();
                var pending = await _dbContext
                    .LibrarySyncJobQueues.WherePendingSync(grantedIds)
                    .Where(x => refreshedIds.Contains(x.PlexLibraryId))
                    .Select(x => x.PlexLibraryId)
                    .ToListAsync(cancellationToken);
                changedPlexLibraryIds.UnionWith(pending);
            }

            if (newLibraryIds.Count > 0 || changedPlexLibraryIds.Count > 0)
            {
                var queueResult = await _commandExecutor.Send(
                    new QueueLibrarySyncJobCommand(
                        [.. newLibraryIds, .. changedPlexLibraryIds],
                        CancelledLibraryIdsToResume: grantedIds
                    ),
                    cancellationToken
                );
                if (queueResult.IsCancelledOrFailed)
                    syncErrors.AddRange(queueResult.Errors);
            }
        }

        if (comparisons.IsCancelledOrFailed)
            syncErrors.AddRange(comparisons.Errors);
        if (syncErrors.Count > 0)
            return Result.Fail<List<PlexLibraryAccessRapport>>(syncErrors).LogIfFailed();

        return Result.Ok(rapportList);
    }

    private async Task<Result> ReconcileComparisonsAsync(
        List<PlexLibraryAccessRapport> rapportList,
        HashSet<int> newLibraryIds,
        CancellationToken bookkeepingToken
    )
    {
        var affectedLibraryIds = rapportList
            .SelectMany(x => x.Data)
            .Where(x => x.State is PlexAccessState.Granted or PlexAccessState.Revoked)
            .Select(x => x.PlexLibraryId)
            .Where(x => !newLibraryIds.Contains(x))
            .Distinct()
            .ToList();
        if (affectedLibraryIds.Count > 0)
        {
            var invalidationResult = await _commandExecutor.Send(
                new InvalidateLibraryComparisonJobsCommand(affectedLibraryIds),
                bookkeepingToken
            );
            if (invalidationResult.IsCancelledOrFailed)
                return invalidationResult;
        }

        foreach (var libraryId in affectedLibraryIds)
        {
            var comparisonResult = await _commandExecutor.Send(
                new ScheduleAffectedLibraryComparisonJobsCommand(libraryId),
                bookkeepingToken
            );
            if (comparisonResult.IsCancelledOrFailed)
                return comparisonResult;
        }

        return Result.Ok();
    }

    private Task<Dictionary<(int PlexServerId, string Uuid), PlexLibrary>> LoadExistingLibrariesAsync(
        IReadOnlyDictionary<int, List<PlexLibrary>> incomingLibraries,
        CancellationToken cancellationToken
    )
    {
        var incomingServerIds = incomingLibraries.Keys.ToArray();
        var incomingUuids = incomingLibraries
            .SelectMany(x => x.Value, (_, library) => library.Uuid)
            .Distinct()
            .ToArray();
        return _dbContext
            .PlexLibraries.IgnoreIsEnabledFilter()
            .AsTracking()
            .Where(x => incomingServerIds.Contains(x.PlexServerId) && incomingUuids.Contains(x.Uuid))
            .ToDictionaryAsync(x => (x.PlexServerId, x.Uuid), cancellationToken);
    }

    private async Task AddHistoryEventsAsync(
        List<PlexLibraryAccessRapport> rapportList,
        PlexAccount plexAccount,
        Guid refreshRunId,
        CancellationToken cancellationToken
    )
    {
        var createdAt = DateTime.UtcNow;

        var updatedRows = rapportList
            .SelectMany(rapport =>
                rapport
                    .Data.Where(x => x.State == PlexAccessState.Updated)
                    .Select(row => new
                    {
                        rapport.PlexServerId,
                        row.PlexLibraryId,
                        row.PlexLibraryName,
                        rapport.PlexServerName,
                    })
            )
            .DistinctBy(x => new { x.PlexServerId, x.PlexLibraryId })
            .ToList();

        var existingHistoryKeys = new HashSet<(int PlexServerId, int PlexLibraryId)>();

        if (updatedRows.Count > 0)
        {
            var updatedServerIds = updatedRows.Select(x => x.PlexServerId).Distinct().ToList();
            var updatedLibraryIds = updatedRows.Select(x => x.PlexLibraryId).Distinct().ToList();

            var existingHistory = await _dbContext
                .PlexLibraryAccessHistoryEvents.Where(x =>
                    x.PlexAccountId == plexAccount.Id
                    && x.PlexServerId.HasValue
                    && x.PlexLibraryId.HasValue
                    && updatedServerIds.Contains(x.PlexServerId.Value)
                    && updatedLibraryIds.Contains(x.PlexLibraryId.Value)
                )
                .Select(x => new { x.PlexServerId, x.PlexLibraryId })
                .Distinct()
                .ToListAsync(cancellationToken);

            existingHistoryKeys = existingHistory
                .Select(x => (x.PlexServerId!.Value, x.PlexLibraryId!.Value))
                .ToHashSet();
        }

        foreach (var rapport in rapportList)
        {
            foreach (var row in rapport.Data.Where(x => x.State is PlexAccessState.Granted or PlexAccessState.Revoked))
            {
                await _dbContext.PlexLibraryAccessHistoryEvents.AddAsync(
                    new PlexLibraryAccessHistoryEvent
                    {
                        RefreshRunId = refreshRunId,
                        PlexAccountId = plexAccount.Id,
                        PlexAccountNameSnapshot = plexAccount.DisplayName,
                        PlexServerId = rapport.PlexServerId,
                        PlexServerNameSnapshot = rapport.PlexServerName,
                        PlexLibraryId = row.PlexLibraryId,
                        PlexLibraryNameSnapshot = row.PlexLibraryName,
                        State = row.State,
                        CreatedAt = createdAt,
                    },
                    cancellationToken
                );
            }
        }

        foreach (var updatedRow in updatedRows)
        {
            var historyKey = (updatedRow.PlexServerId, updatedRow.PlexLibraryId);
            if (existingHistoryKeys.Contains(historyKey))
                continue;

            await _dbContext.PlexLibraryAccessHistoryEvents.AddAsync(
                new PlexLibraryAccessHistoryEvent
                {
                    RefreshRunId = refreshRunId,
                    PlexAccountId = plexAccount.Id,
                    PlexAccountNameSnapshot = plexAccount.DisplayName,
                    PlexServerId = updatedRow.PlexServerId,
                    PlexServerNameSnapshot = updatedRow.PlexServerName,
                    PlexLibraryId = updatedRow.PlexLibraryId,
                    PlexLibraryNameSnapshot = updatedRow.PlexLibraryName,
                    State = PlexAccessState.Granted,
                    CreatedAt = DateTime.UtcNow,
                },
                cancellationToken
            );
        }
    }

    private static PlexLibraryAccessRapport FindOrCreate(
        List<PlexLibraryAccessRapport> rapportList,
        int plexServerId,
        string plexAccountName,
        string plexServerName
    )
    {
        var x = rapportList.FirstOrDefault(x => x.PlexServerId == plexServerId);
        if (x is not null)
            return x;

        rapportList.Add(new PlexLibraryAccessRapport(plexAccountName, plexServerId, plexServerName));
        return rapportList.Last();
    }
}
