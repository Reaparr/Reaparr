namespace Reaparr.Application;

public class UpdateUserSettingsEndpointRequest
{
    [FromBody]
    public SettingsModelDTO? SettingsModelDto { get; set; }
}

public class UpdateUserSettingsEndpointRequestValidator : Validator<UpdateUserSettingsEndpointRequest>
{
    public UpdateUserSettingsEndpointRequestValidator()
    {
        RuleFor(x => x).NotNull();
        RuleFor(x => x.SettingsModelDto)
            .NotNull()
            .DependentRules(() =>
            {
                RuleFor(x => x.SettingsModelDto!.ConfirmationSettings).NotNull();
                RuleFor(x => x.SettingsModelDto!.DateTimeSettings)
                    .NotNull()
                    .DependentRules(() =>
                    {
                        RuleFor(x => x.SettingsModelDto!.DateTimeSettings.TimeZone)
                            .Cascade(CascadeMode.Stop)
                            .NotEmpty()
                            .Must(timeZone => TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _));
                    });
                RuleFor(x => x.SettingsModelDto!.DebugSettings).NotNull();
                RuleFor(x => x.SettingsModelDto!.DisplaySettings).NotNull();
                RuleFor(x => x.SettingsModelDto!.DownloadManagerSettings)
                    .NotNull()
                    .DependentRules(() =>
                    {
                        RuleFor(x => x.SettingsModelDto!.DownloadManagerSettings.DownloadSchedule)
                            .NotNull()
                            .DependentRules(() =>
                            {
                                RuleFor(x => x.SettingsModelDto!.DownloadManagerSettings.DownloadSchedule.Days)
                                    .Cascade(CascadeMode.Stop)
                                    .NotNull()
                                    .Must(DownloadSchedule.IsValidDays);
                            });
                    });
                RuleFor(x => x.SettingsModelDto!.GeneralSettings).NotNull();
                RuleFor(x => x.SettingsModelDto!.LanguageSettings).NotNull();
                RuleFor(x => x.SettingsModelDto!.ServerSettings)
                    .NotNull()
                    .DependentRules(() =>
                    {
                        RuleFor(x => x.SettingsModelDto!.ServerSettings.Data).NotNull();
                        RuleForEach(x => x.SettingsModelDto!.ServerSettings.Data)
                            .Cascade(CascadeMode.Stop)
                            .NotNull()
                            .Must(server => ServerDownloadSchedule.IsValid(server.DownloadSchedule))
                            .WithMessage("Invalid server download change point or limit.");
                    });
                RuleFor(x => x.SettingsModelDto!.NetworkSettings).NotNull();
            });
    }
}

public class UpdateUserSettingsEndpoint : Endpoint<UpdateUserSettingsEndpointRequest, SettingsModelDTO>
{
    private readonly IUserSettings _userSettings;
    private readonly ITelemetry _telemetry;
    private readonly IScheduler _scheduler;
    private readonly IReaparrDbContext _dbContext;
    private readonly IDownloadQueue _downloadQueue;
    private static readonly SemaphoreSlim _updateGate = new(1, 1);

    public UpdateUserSettingsEndpoint(
        IUserSettings userSettings,
        ITelemetry telemetry,
        IScheduler scheduler,
        IReaparrDbContext dbContext,
        IDownloadQueue downloadQueue
    )
    {
        _userSettings = userSettings;
        _telemetry = telemetry;
        _scheduler = scheduler;
        _dbContext = dbContext;
        _downloadQueue = downloadQueue;
    }

    public override void Configure()
    {
        Put(ApiRoutes.SettingsController + "/");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<SettingsModelDTO>))
                .Produces(StatusCodes.Status400BadRequest, typeof(BaseResultDTO))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(UpdateUserSettingsEndpointRequest req, CancellationToken ct)
    {
        await _updateGate.WaitAsync(ct);
        try
        {
            var wasInSetup = _userSettings.GeneralSettings.FirstTimeSetup;
            var settings = req.SettingsModelDto!.ToModel(_userSettings);

            var timeZoneChanged = _userSettings.DateTimeSettings.TimeZone != settings.DateTimeSettings.TimeZone;
            var previous = _userSettings.DownloadManagerSettings.DownloadSchedule;
            var updated = settings.DownloadManagerSettings.DownloadSchedule;
            var globalChanged = previous != updated;
            var changedSchedules = GetChangedSchedules(
                _userSettings.ServerSettings,
                settings.ServerSettings,
                timeZoneChanged
            );
            var requestedTelemetry = settings.GeneralSettings.ShareUsageAndErrorReports;
            settings.GeneralSettings.ShareUsageAndErrorReports = _userSettings
                .GeneralSettings
                .ShareUsageAndErrorReports;
            _userSettings.UpdateSettings(settings);
            await _telemetry.SetTelemetryEnabledAsync(requestedTelemetry);
            if (wasInSetup && !_userSettings.GeneralSettings.FirstTimeSetup)
                _telemetry.SetupCompleted();

            // Both adding a restriction and removing one must interrupt the queue's current wait.
            if ((globalChanged || timeZoneChanged) && (HasPauses(previous) || HasPauses(updated)))
                (await _downloadQueue.CheckDownloadQueueForAllServers(CancellationToken.None)).LogIfFailed();
            else if (changedSchedules.Count > 0)
            {
                var ids = await _dbContext
                    .PlexServers.Where(x => changedSchedules.Contains(x.MachineIdentifier))
                    .Select(x => x.Id)
                    .ToListAsync(CancellationToken.None);
                if (ids.Count > 0)
                    (await _downloadQueue.CheckDownloadQueue(ids, CancellationToken.None)).LogIfFailed();
            }

            if (timeZoneChanged || globalChanged || changedSchedules.Count > 0)
            {
                var result = await Result.Try(async Task () =>
                {
                    if (timeZoneChanged)
                        await _scheduler.RescheduleJob(
                            UpdateScheduledDownloadLimitsJob.GetTriggerKey(),
                            UpdateScheduledDownloadLimitsJob.CreateTrigger(_userSettings.DateTimeSettings.TimeZone),
                            CancellationToken.None
                        );

                    await _scheduler.TriggerJob(
                        UpdateScheduledDownloadLimitsJob.GetJobKey(),
                        cancellationToken: CancellationToken.None
                    );
                });
                result.LogIfFailed();
            }

            await Send.FluentResult(Result.Ok(_userSettings), x => x.ToDTO(_telemetry.IsDisabledByEnvironment), ct);
        }
        finally
        {
            _updateGate.Release();
        }
    }

    private static bool HasPauses(DownloadSchedule schedule) =>
        schedule.Enabled && schedule.Days.Values.Any(day => day.ContainsValue(DownloadSchedule.Pause));

    private static List<string> GetChangedSchedules(
        PlexServerSettingsModule previous,
        PlexServerSettingsModule updated,
        bool timeZoneChanged
    )
    {
        var active = new Dictionary<string, ServerDownloadSchedule>(StringComparer.Ordinal);
        foreach (var server in previous.Data.DistinctBy(x => x.MachineIdentifier, StringComparer.Ordinal))
            if (server.DownloadSchedule is { Enabled: true } schedule)
                active.Add(server.MachineIdentifier, schedule);

        var changed = new List<string>();
        foreach (var server in updated.Data.DistinctBy(x => x.MachineIdentifier, StringComparer.Ordinal))
        {
            if (server.DownloadSchedule is not { Enabled: true } schedule)
                continue;

            if (!active.Remove(server.MachineIdentifier, out var before) || before != schedule || timeZoneChanged)
                changed.Add(server.MachineIdentifier);
        }

        changed.AddRange(active.Keys);
        return changed;
    }
}
