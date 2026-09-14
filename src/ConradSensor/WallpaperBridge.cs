using System.IO;
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ConradSensor;

internal sealed record WallpaperState(
    TemperatureSnapshot? Snapshot, bool HeatwaveActive, bool Busy, string? Error);

internal sealed record WallpaperCommand(string Action, bool? Enabled, GpuControlRequest? Settings);

// Only the paired local wallpaper can read sensors or request a GPU change.
// Hardware writes remain in NativeGpuControlService, including UAC and restoration.
internal sealed class WallpaperBridge : IAsyncDisposable
{
    internal const int Port = 19187;
    private readonly WebApplication _host;
    public WallpaperState State { get; set; } = new(null, false, false, null);
    public string Address => _host.Urls.Single();

    public static string LoadToken()
    {
        var directory = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "ConradSensor");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "wallpaper-token.txt");
        if (File.Exists(path)) return File.ReadAllText(path).Trim();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(path, token);
        return token;
    }

    public WallpaperBridge(string token, Func<Task<GpuControlState>> readGpu,
        Func<WallpaperCommand, Task> command, int port = Port)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, port);
            options.Limits.MaxRequestBodySize = 2048;
        });
        _host = builder.Build();
        _host.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            // File-based wallpapers have an opaque origin. A random pairing token
            // is required on every real request; preflight never exposes data.
            context.Response.Headers.AccessControlAllowOrigin = "*";
            if (context.Request.Method == "OPTIONS")
            {
                context.Response.Headers.AccessControlAllowMethods = "GET, POST, OPTIONS";
                context.Response.Headers.AccessControlAllowHeaders = "Content-Type, X-Conrad-Token";
                context.Response.StatusCode = 204;
                return;
            }
            if (!CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes(context.Request.Headers["X-Conrad-Token"].ToString()),
                System.Text.Encoding.UTF8.GetBytes(token)))
            {
                context.Response.StatusCode = 401;
                return;
            }
            await next(context);
        });
        _host.MapGet("/state", () => State);
        _host.MapGet("/gpu", async () => await readGpu());
        _host.MapPost("/command", async (WallpaperCommand request) =>
        {
            if (!(request.Action == "heatwave" && request.Enabled.HasValue) &&
                !(request.Action == "apply" && request.Settings is not null))
                return Results.BadRequest(new { error = "Commande inconnue ou incomplète." });
            try
            {
                await command(request);
                return Results.Ok(State);
            }
            catch (Exception exception)
            {
                return Results.Json(new { error = exception.Message }, statusCode: 409);
            }
        });
    }

    public Task StartAsync() => _host.StartAsync();
    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await _host.StopAsync(timeout.Token); }
        catch (OperationCanceledException) { }
        await _host.DisposeAsync();
    }
}
