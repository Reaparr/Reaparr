namespace Reaparr.Application;

public class UpdatePlexAccountByIdEndpointRequest
{
    [FromBody]
    public PlexAccountDTO? PlexAccountDTO { get; init; }
}

public class UpdatePlexAccountByIdEndpointRequestValidator : Validator<UpdatePlexAccountByIdEndpointRequest>
{
    public UpdatePlexAccountByIdEndpointRequestValidator()
    {
        RuleFor(x => x.PlexAccountDTO)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.PlexAccountDTO!.Id).GreaterThan(0);
                RuleFor(x => x.PlexAccountDTO!.DisplayName).NotEmpty();
                RuleFor(x => x.PlexAccountDTO!.Username)
                    .NotEmpty()
                    .MinimumLength(5)
                    .When(m => string.IsNullOrEmpty(m.PlexAccountDTO!.CustomAuthenticationToken));

                RuleFor(x => x.PlexAccountDTO!.Password)
                    .NotEmpty()
                    .MinimumLength(5)
                    .When(m => string.IsNullOrEmpty(m.PlexAccountDTO!.CustomAuthenticationToken));
                RuleFor(x => x.PlexAccountDTO!.AuthenticationToken)
                    .NotEmpty()
                    .When(m =>
                        m.PlexAccountDTO!.IsValidated
                        && m.PlexAccountDTO.Username != string.Empty
                        && m.PlexAccountDTO.Password != string.Empty
                    );
            });
    }
}

public class UpdatePlexAccountByIdEndpoint : Endpoint<UpdatePlexAccountByIdEndpointRequest, ResultDTO<PlexAccountDTO>>
{
    private readonly IReaparrDbContext _dbContext;
    private readonly ICommandExecutor _commandExecutor;
    private readonly ITelemetry _telemetry;

    public UpdatePlexAccountByIdEndpoint(
        IReaparrDbContext dbContext,
        ICommandExecutor commandExecutor,
        ITelemetry telemetry
    )
    {
        _dbContext = dbContext;
        _commandExecutor = commandExecutor;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Put(ApiRoutes.PlexAccountController);

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<PlexAccountDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status404NotFound, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(UpdatePlexAccountByIdEndpointRequest req, CancellationToken ct)
    {
        var plexAccountDTO = req.PlexAccountDTO!;
        var update = await _dbContext.ExecuteTransactionAsync<(
            PlexAccount? Account,
            bool Duplicate,
            RefreshPlexServerAccessRapport? Revoked
        )>(
            async (db, token) =>
            {
                var current = await db
                    .PlexAccounts.AsTracking()
                    .IncludeServerAndLibraryAccessForActiveServers()
                    .GetAsync(plexAccountDTO.Id, token);
                if (current is null)
                    return (null, false, null);

                var replacingIdentity = current.Uuid != plexAccountDTO.Uuid;
                if (replacingIdentity && await db.PlexAccounts.AnyAsync(x => x.Uuid == plexAccountDTO.Uuid, token))
                    return (null, true, null);

                var updated = plexAccountDTO.ToModel();
                if (!replacingIdentity && current.GetAuthToken == updated.GetAuthToken)
                {
                    updated.SubscriptionStatus = current.SubscriptionStatus;
                    updated.IsValidated = current.IsValidated;
                    updated.ValidatedAt = current.ValidatedAt;
                }
                db.Entry(current).CurrentValues.SetValues(updated);
                await db.SaveChangesAsync(token);
                if (!replacingIdentity)
                    return (current, false, null);

                // A repeat update cannot rediscover these admissions once the old identity's grants are gone.
                var grants = db.PlexAccountLibraries.IgnoreQueryFilters().Where(x => x.PlexAccountId == current.Id);
                await db
                    .LibrarySyncJobQueues.Where(x =>
                        x.Status == LibrarySyncJobStatus.Queued || x.Status == LibrarySyncJobStatus.Processing
                    )
                    .Where(x => grants.Any(g => g.PlexLibraryId == x.PlexLibraryId && g.PlexServerId == x.PlexServerId))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.PendingCancellationAccountId, current.Id), token);
                var revoked = await RevokeServerLibraryLinks.RemoveAllAsync(db, current, null, token);
                return (updated, false, revoked);
            },
            ct
        );
        if (update.IsCancelledOrFailed)
        {
            await Send.FluentResult(update.LogIfFailed().ToResult(), ct);
            return;
        }

        var (account, duplicate, removed) = update.Value;
        if (duplicate)
        {
            var badResult = ResultExtensions.Create400BadRequestResult("An account with the same UUID already exists");
            await Send.FluentResult(badResult.LogWarning(), ct);
            return;
        }

        if (account is null)
        {
            await Send.FluentResult(ResultExtensions.EntityNotFound(nameof(PlexAccount), plexAccountDTO.Id), ct);
            return;
        }

        _telemetry.PlexAccountChanged(TelemetryAction.Update, account.Id, account);
        var cancellation = await RevokeServerLibraryLinks.CancelSyncJobsWithoutEnabledAccessAsync(
            _dbContext,
            _commandExecutor,
            removed?.RevokedLibraryAccess ?? [],
            CancellationToken.None,
            retryAccountId: account.Id
        );
        if (removed is { Access.Count: > 0 })
        {
            var rebuild = await _commandExecutor.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None);
            rebuild.LogIfFailed();
        }
        var response = Result.Ok(account.ToDTO());
        if (cancellation.IsCancelledOrFailed)
        {
            var error = new Error(
                "Account saved and access revoked, but library sync cancellation is incomplete. Retry the update to finish cleanup."
            );
            response.WithError(error.CausedBy(cancellation.Errors)).LogIfFailed();
        }
        await Send.FluentResult(response, ct);
    }
}
