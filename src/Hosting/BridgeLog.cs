using Serilog;
using Serilog.Events;
using Serilog.Formatting.Json;

namespace HidStatusBridge;

public sealed class BridgeLog(string directory, long limit = 1_048_576, int retained = 7) : IDisposable
{
    private readonly Serilog.Core.Logger logger = new LoggerConfiguration()
        .WriteTo.Console(new JsonFormatter(), standardErrorFromLevel: LogEventLevel.Verbose)
        .WriteTo.File(new JsonFormatter(), Path.Combine(directory, "bridge-.log"),
            rollingInterval: RollingInterval.Day, fileSizeLimitBytes: limit,
            rollOnFileSizeLimit: true, retainedFileCountLimit: retained)
        .CreateLogger();

    public void Started(int port, bool loopback) =>
        logger.Information("Listening on port {Port}, loopback: {Loopback}", port, loopback);
    public void ScanTimedOut() => logger.Error("Device scan exceeded two minutes. Exiting for recovery.");
    public void Failed(Exception error) =>
        logger.Error("Operation failed: {ErrorType}", error.GetType().Name);
    public void ReadFailed(byte id) => logger.Warning("Cannot read feature {ReportId}", id);
    public void Dispose() => logger.Dispose();
}
