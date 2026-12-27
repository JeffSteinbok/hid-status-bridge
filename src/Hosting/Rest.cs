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
        BridgeLog log, Action<IServiceCollection>? configureService,
        string? identityDirectory = null, TimeProvider? clock = null, Action? scanTimeout = null)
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
        var hosts = options.AllowedHosts.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Rejects DNS-rebinding requests: a rebound page is always addressed by a hostname.
        app.Use(async (context, next) =>
        {
            var host = context.Request.Host.Host.TrimEnd('.');
            if (host.Length == 0 || !(IPAddress.TryParse(host.Trim('[', ']'), out _) ||
                host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || hosts.Contains(host)))
            {
                context.Response.StatusCode = StatusCodes.Status421MisdirectedRequest;
                return;
            }
            await next(context);
        });
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            });
            await next(context);
        });
        app.UseExceptionHandler(handler => handler.Run(context =>
        {
            var error = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()!.Error;
            log.Failed(error);
            return Results.Problem("Device operation failed.").ExecuteAsync(context);
        }));
        using var reader = new StreamReader(typeof(Rest).Assembly.GetManifestResourceStream("status.html")!);
        var page = reader.ReadToEnd();
        app.MapGet("/", () => Results.Content(page, "text/html"));
        foreach (var (route, name, type) in new[]
        {
            ("/favicon.ico", "favicon.ico", "image/x-icon"),
            ("/favicon-16.png", "favicon-16.png", "image/png"),
            ("/favicon-32.png", "favicon-32.png", "image/png"),
            ("/apple-touch-icon.png", "apple-touch-icon.png", "image/png"),
            ("/logo.png", "logo.png", "image/png")
        })
        {
            using var stream = typeof(Rest).Assembly.GetManifestResourceStream("assets/" + name)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var bytes = copy.ToArray();
            app.MapGet(route, () => Results.Bytes(bytes, type));
        }
        var gate = new SemaphoreSlim(1);
        var identity = new Lazy<BridgeIdentity>(() => new(identityDirectory ?? DeviceSelection.Profile));
        var allowed = options.DeviceIds.ToHashSet(StringComparer.Ordinal);
        clock ??= TimeProvider.System;
        app.MapGet("/devices", (HttpResponse response) => Poll(response, View.Inventory));
        app.MapGet("/status", (HttpResponse response) => Poll(response, View.Status));
        app.MapGet("/v1/snapshot", (HttpResponse response) => Poll(response, View.Snapshot));

        async Task<IResult> Poll(HttpResponse response, View view)
        {
            if (!await gate.WaitAsync(0))
            {
                response.Headers.RetryAfter = Snapshot.PollSeconds.ToString();
                return Results.StatusCode(429);
            }
            try
            {
                using var watchdog = scanTimeout == null ? null : new ScanWatchdog(clock, scanTimeout);
                var start = clock.GetUtcNow();
                var selected = DeviceSelection.Select(platform, catalog, identity.Value, allowed);
                return view switch
                {
                    // Dense response indexes reveal no gaps from unselected local interfaces.
                    View.Inventory => Results.Ok(selected.Select((m, index) =>
                        m.Device.Info with { InterfaceIndex = index }).ToArray()),
                    View.Status => Results.Ok(selected.Select(m =>
                        Reports.Decode(m.Template, m.Device.ReadFeature, log.ReadFailed)).ToArray()),
                    View.Snapshot => Results.Ok(Snapshot.Read(selected, identity.Value, log, start, clock)),
                    _ => throw new InvalidOperationException()
                };
            }
            finally { gate.Release(); }
        }
        app.Lifetime.ApplicationStarted.Register(() =>
            log.Started(options.Port, IPAddress.IsLoopback(options.BindAddress)));
        return app;
    }

    private enum View { Inventory, Status, Snapshot }

    // A queued timer callback must never terminate a later scan.
    private sealed class ScanWatchdog : IDisposable
    {
        private readonly ITimer timer;
        private Action? timeout;

        public ScanWatchdog(TimeProvider clock, Action onTimeout)
        {
            timeout = onTimeout;
            timer = clock.CreateTimer(_ => Interlocked.Exchange(ref timeout, null)?.Invoke(),
                null, TimeSpan.FromMinutes(2), Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref timeout, null);
            timer.Dispose();
        }
    }
}
