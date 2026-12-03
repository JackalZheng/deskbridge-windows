using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MuseDesktop;

internal enum CheckState
{
    Ok,
    Missing,
    Warn,
}

internal sealed record CheckItem(string Id, string Title, CheckState State, string Detail);

/// <summary>
/// The readiness checks behind the Setup window: Tailscale installed and
/// connected, the bridge listening, and OpenSSH Server. Everything here is
/// read-only; nothing is changed.
/// </summary>
internal static class SetupChecks
{
    public const string TailscaleDownloadUrl = "https://tailscale.com/download/windows";

    public static List<CheckItem> Run(BridgeServer? bridge)
    {
        var items = new List<CheckItem>();

        var tailscale = FindTailscale();
        items.Add(tailscale is null
            ? new CheckItem("tailscale_installed", "Tailscale is installed", CheckState.Missing,
                "Not found. Tailscale is the private network your Muse uses to reach this PC.")
            : new CheckItem("tailscale_installed", "Tailscale is installed", CheckState.Ok, tailscale));

        var addresses = BridgeServer.TailnetAddresses();
        if (addresses.Count > 0)
        {
            items.Add(new CheckItem("tailscale_connected", "Tailscale is connected", CheckState.Ok,
                "This PC's Tailscale address: " + string.Join(", ", addresses)));
        }
        else
        {
            var why = tailscale is null
                ? "Install Tailscale first."
                : DescribeTailscaleState(tailscale);
            items.Add(new CheckItem("tailscale_connected", "Tailscale is connected", CheckState.Missing,
                "No Tailscale address (100.64.0.0/10) on this PC. " + why));
        }

        items.Add(CheckBridge(bridge));
        items.Add(CheckSshd());
        return items;
    }

    private static CheckItem CheckBridge(BridgeServer? bridge)
    {
        const string id = "bridge_listening";
        const string title = "DeskBridge is listening";
        if (bridge is not null)
        {
            if (!bridge.Running)
            {
                return new CheckItem(id, title, CheckState.Missing,
                    bridge.LastError is null
                        ? "The bridge did not start."
                        : "The bridge did not start: " + bridge.LastError);
            }
            var on = string.Join(", ", bridge.BindAddresses.Select(a => a + ":" + BridgeServer.Port));
            if (bridge.Paused)
            {
                return new CheckItem(id, title, CheckState.Warn, "Paused from the tray menu. " + on);
            }
            return new CheckItem(id, title, CheckState.Ok, on);
        }

        // No bridge object (command-line report): ask the port directly.
        try
        {
            using var client = new TcpClient();
            var connect = client.ConnectAsync("127.0.0.1", BridgeServer.Port);
            if (connect.Wait(1000) && client.Connected)
            {
                return new CheckItem(id, title, CheckState.Ok, "127.0.0.1:" + BridgeServer.Port);
            }
        }
        catch
        {
            // fall through to Missing
        }
        return new CheckItem(id, title, CheckState.Missing, "Nothing is listening on 127.0.0.1:" + BridgeServer.Port);
    }

    private static CheckItem CheckSshd()
    {
        const string id = "sshd";
        const string title = "OpenSSH Server (sshd) is running";
        const string why = "Needed only if your Muse should run commands on this PC over SSH.";
        var installed = File.Exists(Path.Combine(Environment.SystemDirectory, "OpenSSH", "sshd.exe"));
        if (!installed)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\sshd");
                installed = key is not null;
            }
            catch { /* treat as not installed */ }
        }
        if (!installed)
        {
            return new CheckItem(id, title, CheckState.Missing, "Not installed. " + why);
        }

        var running = false;
        try
        {
            var procs = Process.GetProcessesByName("sshd");
            running = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
        }
        catch { /* leave running = false */ }
        return running
            ? new CheckItem(id, title, CheckState.Ok, "Running.")
            : new CheckItem(id, title, CheckState.Missing, "Installed but not running. " + why);
    }

    /// <summary>tailscale.exe in Program Files, or on PATH. Null if not found.</summary>
    internal static string? FindTailscale()
    {
        var candidates = new List<string>();
        foreach (var folder in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        })
        {
            if (!string.IsNullOrEmpty(folder))
            {
                candidates.Add(Path.Combine(folder, "Tailscale", "tailscale.exe"));
            }
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(Path.Combine(dir.Trim().Trim('"'), "tailscale.exe")); }
            catch (ArgumentException) { /* invalid PATH entry */ }
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    // `tailscale status --json` tells "not signed in" from "stopped". Best
    // effort with a short timeout; the check does not depend on it.
    private static string DescribeTailscaleState(string tailscaleExe)
    {
        try
        {
            var psi = new ProcessStartInfo(tailscaleExe, "status --json")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return "Open Tailscale and sign in.";
            var output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(4000))
            {
                try { p.Kill(); } catch { }
                return "Open Tailscale and sign in.";
            }
            using var doc = JsonDocument.Parse(output.Result);
            var state = doc.RootElement.TryGetProperty("BackendState", out var s) ? s.GetString() : null;
            return state switch
            {
                "NeedsLogin" or "NoState" => "Tailscale is installed but you are not signed in: open Tailscale and sign in.",
                "Stopped" => "Tailscale is installed but turned off: open Tailscale and click Connect.",
                "Starting" => "Tailscale is still starting; check again in a moment.",
                "Running" => "Tailscale reports it is running; check again in a moment.",
                _ => "Open Tailscale and sign in.",
            };
        }
        catch
        {
            return "Open Tailscale and sign in.";
        }
    }

    public static string FormatReport(IEnumerable<CheckItem> items)
    {
        var sb = new StringBuilder();
        foreach (var item in items)
        {
            sb.Append(item.Id).Append(": ").Append(item.State.ToString().ToUpperInvariant())
                .Append(" - ").AppendLine(item.Detail);
        }
        return sb.ToString();
    }

    /// <summary>
    /// <c>--setup-report FILE</c> writes the checks to FILE and exits;
    /// <c>--setup-snapshot FILE.png</c> renders the Setup window to a PNG
    /// without showing it. Both exist so the window can be tested without a
    /// person looking at the screen. Exit code 0 done, 2 usage or error.
    /// </summary>
    public static bool TryRunCommand(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0) return false;
        var report = args[0].Equals("--setup-report", StringComparison.OrdinalIgnoreCase);
        var snapshot = args[0].Equals("--setup-snapshot", StringComparison.OrdinalIgnoreCase);
        if (!report && !snapshot) return false;
        if (args.Length < 2) { exitCode = 2; return true; }
        try
        {
            var items = Run(null);
            if (report)
            {
                File.WriteAllText(args[1], FormatReport(items), new UTF8Encoding(false));
            }
            else
            {
                ApplicationConfiguration.Initialize();
                using var form = new SetupForm(null);
                form.RenderSnapshot(items, args[1]);
            }
        }
        catch
        {
            exitCode = 2;
        }
        return true;
    }
}
