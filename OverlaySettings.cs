using System.Text.Json;
using System.Text.Json.Serialization;

namespace BeijingTimeOverlay;

internal sealed class OverlaySettings
{
    public int? Left { get; set; }

    public int? Top { get; set; }

    public string? MonitorId { get; set; }

    public bool FollowPrimaryScreen { get; set; } = true;

    public double? RightOffsetDip { get; set; }

    public double? BottomOffsetDip { get; set; }

    public bool TopMost { get; set; } = true;

    public bool ClickThrough { get; set; }

    public bool HideWhenFullscreen { get; set; }

    public bool ShowPacificTimeOnHover { get; set; } = true;

    public bool StartWithWindows { get; set; }

    // Set once startup has been turned on by default, so that turning it off
    // from the menu is respected afterwards.
    public bool StartupConfigured { get; set; }
}

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BeijingTimeOverlay",
        "settings.json");

    public static OverlaySettings Load() => Load(SettingsPath, File.ReadAllText);

    internal static OverlaySettings Load(string path) => Load(path, File.ReadAllText);

    internal static OverlaySettings Load(string path, Func<string, string> readAllText)
    {
        try
        {
            // Do not ask File.Exists first: it also returns false when access is
            // denied, which must not look like a first run.
            var settings = JsonSerializer.Deserialize<OverlaySettings>(readAllText(path), JsonOptions);
            if (settings is not null)
            {
                // A huge number is read as infinity, which JSON cannot store
                // again. Treat it like a missing offset.
                settings.RightOffsetDip = FiniteOrNull(settings.RightOffsetDip);
                settings.BottomOffsetDip = FiniteOrNull(settings.BottomOffsetDip);
                return settings;
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new OverlaySettings();
        }
        catch (IOException)
        {
            // A broken or temporarily locked settings file should not prevent the clock from starting.
        }
        catch (UnauthorizedAccessException)
        {
            // User profile policy can deny access to roaming settings; use defaults and keep the clock available.
        }
        catch (JsonException)
        {
            // Fall back to defaults for malformed user settings.
        }

        // Only a missing file means a first run. Otherwise do not turn startup
        // on again for a user who may have turned it off.
        return new OverlaySettings { StartupConfigured = true };
    }

    private static double? FiniteOrNull(double? value) =>
        value is double number && double.IsFinite(number) ? number : null;

    public static void Save(OverlaySettings settings) => Save(settings, SettingsPath);

    internal static void Save(OverlaySettings settings, string path)
    {
        try
        {
            var directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);

            var temporaryPath = path + ".tmp";
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, path, overwrite: true);
        }
        catch (IOException)
        {
            // Losing a preference should not crash a background utility.
        }
        catch (UnauthorizedAccessException)
        {
            // The clock remains usable even if its preferences cannot be persisted.
        }
    }
}
