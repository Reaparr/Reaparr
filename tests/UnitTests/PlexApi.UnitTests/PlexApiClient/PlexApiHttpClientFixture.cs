using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Reaparr.Application;

namespace Reaparr.PlexApi.UnitTests;

internal sealed class PlexApiHttpClientFixture(ILogger log) : IDisposable
{
    private readonly List<ServiceProvider> _serviceProviders = [];

    public HttpClient Create(HttpMessageHandler transport)
    {
        var services = new ServiceCollection();
        services.AddSingleton(log);
        services.RegisterDefaultHttpClient();
        services.AddHttpClient(HttpClientModule.DefaultClientName).ConfigurePrimaryHttpMessageHandler(() => transport);

        var serviceProvider = services.BuildServiceProvider();
        _serviceProviders.Add(serviceProvider);
        return serviceProvider
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(HttpClientModule.DefaultClientName);
    }

    public PlexApiClientFactory CreateAccountFactory(HttpStatusCode status, string body) =>
        CreateAccountFactory(new AccountResponseHandler(status, body));

    public PlexApiClientFactory CreateAccountFactory(HttpMessageHandler transport)
    {
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        clients.Setup(x => x.CreateClient(HttpClientModule.DefaultClientName)).Returns(() => Create(transport));
        return new PlexApiClientFactory(
            _ => throw new InvalidOperationException("Unexpected legacy client"),
            Mock.Of<Reaparr.Data.Contracts.IReaparrDbContextFactory>(),
            clients.Object
        );
    }

    private sealed class AccountResponseHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
            );
    }

    public void Dispose()
    {
        foreach (var serviceProvider in _serviceProviders)
            serviceProvider.Dispose();

        _serviceProviders.Clear();
    }
}
