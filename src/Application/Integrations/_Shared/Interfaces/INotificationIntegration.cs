namespace Reaparr.Application;

public partial interface INotificationIntegration : ISetupAsync, IStopAsync
{
    Task CheckDestinationsOnStartupAsync(CancellationToken cancellationToken);

    TestConnectionResult? GetStartupCheck(AppriseIntegration integration);

    TestConnectionResult? GetStartupCheck(WebhookIntegration integration);
}
