namespace Reaparr.Application;

public class GetUserSettingsEndpoint : EndpointWithoutRequest<SettingsModelDTO>
{
    private readonly IUserSettings _userSettings;

    private readonly IAppRuntimeInfo _runtime;

    public GetUserSettingsEndpoint(IUserSettings userSettings, IAppRuntimeInfo runtime)
    {
        _userSettings = userSettings;
        _runtime = runtime;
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
        await Send.FluentResult(Result.Ok(_userSettings), x => x.ToDTO(_runtime.IsTelemetryDisabled), ct);
    }
}
