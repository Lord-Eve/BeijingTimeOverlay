using Microsoft.Win32;
using System.Security;

namespace BeijingTimeOverlay;

internal static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BeijingTimeOverlay";

    public static bool IsEnabled()
    {
        return !string.IsNullOrWhiteSpace(ReadCommand());
    }

    private static string? ReadCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch (SecurityException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Turns startup on the first time the program runs, and repoints an existing
    // entry whose program was moved or deleted. Returns whether settings changed.
    public static bool EnsureRegistered(OverlaySettings settings) =>
        EnsureRegistered(settings, ReadCommand, SetEnabled, File.Exists);

    internal static bool EnsureRegistered(OverlaySettings settings,
        Func<string?> readCommand, Func<bool, bool> setEnabled, Func<string, bool> fileExists)
    {
        if (ShouldRegister(settings.StartupConfigured, readCommand(), fileExists))
        {
            if (!setEnabled(true))
            {
                // Try again on the next launch.
                return false;
            }
        }
        else if (settings.StartupConfigured)
        {
            return false;
        }

        settings.StartWithWindows = !string.IsNullOrWhiteSpace(readCommand());
        settings.StartupConfigured = true;
        return true;
    }

    // The menu item. Returns whether the change could be written.
    public static bool Toggle(OverlaySettings settings) => Toggle(settings, ReadCommand, SetEnabled);

    internal static bool Toggle(OverlaySettings settings, Func<string?> readCommand, Func<bool, bool> setEnabled)
    {
        var enabled = string.IsNullOrWhiteSpace(readCommand());
        if (!setEnabled(enabled))
        {
            return false;
        }

        settings.StartWithWindows = enabled;
        // The user has chosen, even if the default could not be applied before.
        settings.StartupConfigured = true;
        return true;
    }

    internal static bool ShouldRegister(bool configured, string? command, Func<string, bool> fileExists)
    {
        return string.IsNullOrWhiteSpace(command)
            ? !configured
            : !fileExists(GetExecutablePath(command));
    }

    private static string GetExecutablePath(string command)
    {
        command = command.Trim();
        if (!command.StartsWith('"'))
        {
            return command;
        }

        var end = command.IndexOf('"', 1);
        return end < 0 ? command[1..] : command[1..end];
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                return false;
            }

            if (enabled)
            {
                var executable = Environment.ProcessPath ?? Application.ExecutablePath;
                key.SetValue(ValueName, $"\"{executable}\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (SecurityException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
