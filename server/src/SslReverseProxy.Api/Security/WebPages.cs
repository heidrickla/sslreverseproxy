using Microsoft.AspNetCore.StaticFiles;

namespace SslReverseProxy.Api.Security;

/// <summary>Serves the built UI from wwwroot when it is there.</summary>
public static class WebPages
{
    public static void UseWebPages(this WebApplication app)
    {
        if (!app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists) return;
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                var headers = ctx.Context.Response.Headers;
                headers.ContentSecurityPolicy = SecurityHeadersMiddleware.PagePolicy;
                // Vite names each asset by its content; the page that names them is read again each time.
                headers.CacheControl = ctx.Context.Request.Path.StartsWithSegments("/assets")
                    ? "public, max-age=31536000, immutable"
                    : "no-cache";
            },
        });
    }
}
