namespace Reaparr.AppHost;

public static partial class Startup
{
    internal static void UseProductionSpa(this IApplicationBuilder app)
    {
        var files = new StaticFileOptions
        {
            OnPrepareResponse = static response =>
            {
                // These entry points reference hashed assets that can disappear on the next deployment.
                if (
                    response.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                    || response.Context.Request.Path == "/_nuxt/builds/latest.json"
                )
                    response.Context.Response.Headers.CacheControl = "no-store";
            },
        };
        app.UseSpaStaticFiles(files);

        // Never rewrite a missing asset to index.html: the browser would try to load HTML as a module.
        app.UseWhen(
            context =>
                (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                && !context.Request.Path.StartsWithSegments("/api")
                && !context.Request.Path.StartsWithSegments("/_nuxt")
                && !Path.HasExtension(context.Request.Path.Value),
            navigation =>
                navigation.UseSpa(spa =>
                {
                    spa.Options.SourcePath = "ClientApp";
                    spa.Options.DefaultPageStaticFileOptions = files;
                })
        );
    }
}
