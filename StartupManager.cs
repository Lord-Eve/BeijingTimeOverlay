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
    public static bool EnsureRegistered(OverlaySettings settings)
    {
        if (ShouldRegister(settings.StartupConfigured, ReadCommand(), File.Exists))
        {
            if (!SetEnabled(true))
            {
                // Try again on the next launch.
                return false;
            }
        }
        else if (settings.StartupConfigured)
        {
            return false;
        }

        settings.StartWithWindows = IsEnabled();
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
