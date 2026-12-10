using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Moq.Protected;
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

    public PlexApiClientFactory CreateFactory(HttpStatusCode status, string body) =>
        CreateFactory(new StaticResponseHandler(status, body));

    public PlexApiClientFactory CreateFactory(HttpMessageHandler transport)
    {
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        clients.Setup(x => x.CreateClient(HttpClientModule.DefaultClientName)).Returns(() => Create(transport));
        return new PlexApiClientFactory(Mock.Of<Reaparr.Data.Contracts.IReaparrDbContextFactory>(), clients.Object);
    }

    public PlexApiClientFactory CreateFactory(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder
    ) => CreateFactory(new DelegateHandler(responder));

    public static PlexApiClientFactory CreateDirectFactory(HttpMessageHandler transport)
    {
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        clients
            .Setup(x => x.CreateClient(HttpClientModule.DefaultClientName))
            .Returns(() => new HttpClient(transport, disposeHandler: false));
        return new PlexApiClientFactory(Mock.Of<Reaparr.Data.Contracts.IReaparrDbContextFactory>(), clients.Object);
    }

    public static Mock<HttpMessageHandler> CreateStrictHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder
    )
    {
        var handler = new Mock<HttpMessageHandler>(MockBehavior.Strict);
        handler
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>()
            )
            .Returns(responder);
        return handler;
    }

    private sealed class StaticResponseHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
            );
    }

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder
    ) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => responder(request, cancellationToken);
    }

    public void Dispose()
    {
        foreach (var serviceProvider in _serviceProviders)
            serviceProvider.Dispose();

        _serviceProviders.Clear();
    }
}
