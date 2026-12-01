namespace Reaparr.AppHost;

public static partial class Startup
{
    internal static void UseProductionSpa(this IApplicationBuilder app)
    {
        app.UseSpaStaticFiles();
        // UseSpa rewrites unmatched requests to index.html, even methods the static-file server cannot serve.
        app.UseWhen(
            context =>
                (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                && !context.Request.Path.StartsWithSegments("/api"),
            navigation => navigation.UseSpa(spa => spa.Options.SourcePath = "ClientApp")
        );
    }
}
