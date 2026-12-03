using System;
using Microsoft.Win32;

namespace MuseDesktop;

/// <summary>
/// "Start with Windows": a single per-user value under
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run. No elevation, and it
/// is off unless the user turns it on.
/// </summary>
internal static class AutoStart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DeskBridge";

    /// <summary>The command stored in the Run key: the exe, started hidden in the tray.</summary>
    internal static string CommandLine(string exePath) => "\"" + exePath + "\" --minimized";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(ValueName) is string value && value.Length > 0;
    }

    public static void Set(bool enabled)
    {
        if (enabled)
        {
            var exe = Environment.ProcessPath
                ?? throw new InvalidOperationException("cannot find the path of DeskBridge.exe");
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            key.SetValue(ValueName, CommandLine(exe), RegistryValueKind.String);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// <c>DeskBridge.exe --autostart on|off|status</c> changes or reads the
    /// setting and exits without opening a window (for scripts and tests).
    /// Exit code: 0 done / enabled, 1 disabled (status), 2 usage or error.
    /// </summary>
    public static bool TryRunCommand(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0 || !args[0].Equals("--autostart", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        try
        {
            var verb = args.Length > 1 ? args[1].ToLowerInvariant() : "";
            switch (verb)
            {
                case "on":
                    Set(true);
                    break;
                case "off":
                    Set(false);
                    break;
                case "status":
                    exitCode = IsEnabled() ? 0 : 1;
                    break;
                default:
                    exitCode = 2;
                    break;
            }
        }
        catch
        {
            exitCode = 2;
        }
        return true;
    }
}
