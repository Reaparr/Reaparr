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
                updated.SubscriptionStatus =
                    !replacingIdentity && current.GetAuthToken == updated.GetAuthToken
                        ? current.SubscriptionStatus
                        : PlexSubscriptionStatus.Unknown;
                db.Entry(current).CurrentValues.SetValues(updated);
                await db.SaveChangesAsync(token);
                if (!replacingIdentity)
                    return (current, false, null);

                // The old identity's grants are not evidence of access for its replacement.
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
        if (removed is { Access.Count: > 0 })
        {
            var cancellation = await RevokeServerLibraryLinks.CancelSyncJobsWithoutEnabledAccessAsync(
                _dbContext,
                _commandExecutor,
                removed.RevokedLibraryAccess,
                CancellationToken.None
            );
            cancellation.LogIfFailed();
            var rebuild = await _commandExecutor.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None);
            rebuild.LogIfFailed();
        }
        await Send.FluentResult(Result.Ok(account.ToDTO()), ct);
    }
}
