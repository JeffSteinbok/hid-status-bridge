using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HidStatusBridge;

public static class Rest
{
    public static WebApplication Build(ServerOptions options, IHidPlatform platform, Catalog catalog,
        BridgeLog log, Action<IServiceCollection>? configureService)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            Args = []
        });
        configureService?.Invoke(builder.Services);
        builder.Logging.ClearProviders();
        builder.Services.AddRouting();
        builder.WebHost.UseKestrelCore().ConfigureKestrel(server => server.Listen(options.BindAddress, options.Port));
        var app = builder.Build();
        app.UseExceptionHandler(handler => handler.Run(context =>
        {
            var error = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()!.Error;
            log.Failed(error);
            return Results.Problem("Device operation failed.").ExecuteAsync(context);
        }));
        using var reader = new StreamReader(typeof(Rest).Assembly.GetManifestResourceStream("status.html")!);
        var page = reader.ReadToEnd();
        app.MapGet("/", () => Results.Content(page, "text/html"));
        app.MapGet("/devices", () => platform.Discover().Select(d => d.Info).ToArray());
        var gate = new SemaphoreSlim(1);
        app.MapGet("/status", async () =>
        {
            if (!await gate.WaitAsync(0)) return Results.StatusCode(429);
            try
            {
                var statuses = new List<Status>();
                foreach (var device in platform.Discover())
                    if (catalog.Match(device.Info) is { } template)
                        statuses.Add(Reports.Decode(template, device.ReadFeature, log.ReadFailed));
                return Results.Ok(statuses);
            }
            finally { gate.Release(); }
        });
        app.Lifetime.ApplicationStarted.Register(() =>
            log.Started(options.Port, IPAddress.IsLoopback(options.BindAddress)));
        return app;
    }
}
