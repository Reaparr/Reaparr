namespace Reaparr.Application;

public class GetUserSettingsEndpoint : EndpointWithoutRequest<SettingsModelDTO>
{
    private readonly IUserSettings _userSettings;
    private readonly ITelemetry _telemetry;

    public GetUserSettingsEndpoint(IUserSettings userSettings, ITelemetry telemetry)
    {
        _userSettings = userSettings;
        _telemetry = telemetry;
    }

    public override void Configure()
    {
        Get(ApiRoutes.SettingsController + "/");

        Description(x =>
            x.Produces(StatusCodes.Status200OK, typeof(ResultDTO<SettingsModelDTO>))
                .Produces(StatusCodes.Status500InternalServerError, typeof(BaseResultDTO))
        );
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        await Send.FluentResult(Result.Ok(_userSettings), x => x.ToDTO(_telemetry.IsDisabledByEnvironment), ct);
    }
}
