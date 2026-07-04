using Serilog;
using Serilog.Events;
using System.IO;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Central structured logging via Serilog.
/// Writes to both a rolling file and the companion SQLite database.
/// Usage: AppLogger.Log.Information("...", value);
///        AppLogger.Log.ForContext("CorrelationId", id).Debug("...");
/// </summary>
public static class AppLogger
{
    public static ILogger Log { get; private set; } = Serilog.Log.Logger;

    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "logs");

    private static readonly string DbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "companion.db");

    public static void Initialize()
    {
        Directory.CreateDirectory(LogDir);

        Log = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.WithThreadId()
            .Enrich.WithProperty("App", "GustavosCompanion")
            .WriteTo.File(
                path: Path.Combine(LogDir, "gc-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                outputTemplate: "{Timestamp:HH:mm:ss} [{Level:u3}] {CorrelationId} {Message:lj}{NewLine}{Exception}")
            .WriteTo.SQLite(
                sqliteDbPath: DbPath,
                tableName: "AppLogs",
                restrictedToMinimumLevel: LogEventLevel.Information,
                storeTimestampInUtc: true)
            .CreateLogger();

        Serilog.Log.Logger = Log;
    }

    public static void CloseAndFlush() => Serilog.Log.CloseAndFlush();

    // ── Scoped loggers for common domains ─────────────────────────────────────

    public static ILogger ForLlm(string correlationId) =>
        Log.ForContext("Domain", "LLM").ForContext("CorrelationId", correlationId);

    public static ILogger ForUnity(string correlationId) =>
        Log.ForContext("Domain", "Unity").ForContext("CorrelationId", correlationId);

    public static ILogger ForVoice() =>
        Log.ForContext("Domain", "Voice");

    public static ILogger ForMemory() =>
        Log.ForContext("Domain", "Memory");
}
