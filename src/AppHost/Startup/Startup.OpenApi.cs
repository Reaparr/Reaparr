using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace Reaparr.AppHost;

public static partial class Startup
{
    private const string INTERNAL_OPEN_API_DOCUMENT = "internal";

    internal static async Task ExportInternalOpenApiAsync(
        this WebApplication app,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        // Publish the route data sources to API Explorer without starting the server or hosted services.
        app.UseRouting();
        app.MapReaparrEndpoints();
        app.UseEndpoints(_ => { });

        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var provider = services.GetRequiredKeyedService<IOpenApiDocumentProvider>(INTERNAL_OPEN_API_DOCUMENT);
        var document = await provider.GetOpenApiDocumentAsync(cancellationToken);
        if (document.Paths is not { Count: > 0 })
            throw new InvalidOperationException("No internal API routes were discovered.");

        // The HTTP endpoint derives this client default from the request origin.
        document.Servers = [new OpenApiServer { Url = "http://localhost:5000" }];
        var options = services.GetRequiredService<IOptionsMonitor<OpenApiOptions>>().Get(INTERNAL_OPEN_API_DOCUMENT);
        await document.SerializeAsJsonAsync(output, options.OpenApiVersion, cancellationToken);
    }
}
