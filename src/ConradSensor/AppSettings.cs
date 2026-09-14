using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConradSensor;

public enum StartupBehavior
{
    FullWindow,
    Docked,
    TrayOnly,
    LastUsedView
}

public enum WindowView
{
    Full,
    Docked
}

public enum DockCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public sealed record AppSettings
{
    public const string DefaultThemeColorHex = "#55E6A5";

    public int RefreshIntervalSeconds { get; init; } = 2;
    public StartupBehavior StartupBehavior { get; init; } = StartupBehavior.FullWindow;
    public bool DockedAlwaysOnTop { get; init; } = true;
    public DockCorner DockCorner { get; init; } = DockCorner.TopRight;
    public bool StartWithWindows { get; init; }
    public WindowView LastView { get; init; } = WindowView.Full;
    public string ThemeColorHex { get; init; } = DefaultThemeColorHex;
}

internal sealed class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public AppSettingsService(string? settingsPath = null)
    {
        SettingsPath = settingsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ConradSensor",
            "settings.json");
    }

    public string SettingsPath { get; }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(SettingsPath);
            return Normalize(JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings());
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(SettingsPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        var temporaryPath = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(Normalize(settings), JsonOptions));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Settings are optional and must never prevent temperature monitoring.
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup after a failed atomic write.
            }
        }
    }

    public static AppSettings Normalize(AppSettings settings)
    {
        var interval = settings.RefreshIntervalSeconds is 1 or 2 or 5
            ? settings.RefreshIntervalSeconds
            : 2;
        var startup = Enum.IsDefined(settings.StartupBehavior)
            ? settings.StartupBehavior
            : StartupBehavior.FullWindow;
        var corner = Enum.IsDefined(settings.DockCorner)
            ? settings.DockCorner
            : DockCorner.TopRight;
        var lastView = Enum.IsDefined(settings.LastView)
            ? settings.LastView
            : WindowView.Full;
        var themeColor = IsHexColor(settings.ThemeColorHex)
            ? settings.ThemeColorHex.ToUpperInvariant()
            : AppSettings.DefaultThemeColorHex;

        return settings with
        {
            RefreshIntervalSeconds = interval,
            StartupBehavior = startup,
            DockCorner = corner,
            LastView = lastView,
            ThemeColorHex = themeColor
        };
    }

    private static bool IsHexColor(string? value) =>
        value is { Length: 7 } &&
        value[0] == '#' &&
        value[1..].All(Uri.IsHexDigit);
}
