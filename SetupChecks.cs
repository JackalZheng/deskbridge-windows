using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using System.Security.Principal;
using System.Runtime.InteropServices;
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
        items.Add(CheckSshAuthorizedKeys());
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

    /// <summary>
    /// Administrators are authenticated from
    /// %ProgramData%\ssh\administrators_authorized_keys when sshd_config has
    /// <c>Match Group administrators</c>. A key left in ~/.ssh/authorized_keys
    /// is ignored. This check is read-only.
    /// </summary>
    private static CheckItem CheckSshAuthorizedKeys()
    {
        const string id = "ssh_authorized_keys";
        const string title = "sshd will read Muse's key from the right file";
        var user = WindowsIdentity.GetCurrent();
        var isAdmin = IsBuiltinAdministratorsMember(user);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var userFile = Path.Combine(profile, ".ssh", "authorized_keys");
        var adminFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ssh", "administrators_authorized_keys");
        var configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ssh", "sshd_config");

        var effective = userFile;
        var source = "OpenSSH default (.ssh/authorized_keys)";
        try
        {
            var parsed = ParseEffectiveAuthorizedKeys(configPath, profile, isAdmin, userFile);
            effective = parsed.Path;
            source = parsed.Source;
        }
        catch
        {
            if (isAdmin)
            {
                effective = adminFile;
                source = "this account is in Administrators (sshd_config was not parsed)";
            }
        }

        var userHasKey = FileHasPublicKeyLine(userFile);
        var sameFile = string.Equals(Path.GetFullPath(effective), Path.GetFullPath(userFile),
            StringComparison.OrdinalIgnoreCase);

        if (userHasKey && !sameFile)
        {
            return new CheckItem(id, title, CheckState.Warn,
                "This Windows account is in the Administrators group, so sshd reads " +
                effective + " (" + source + "), not " + userFile +
                ". A public key in the user file will be ignored. " +
                "Run Set up Muse connection, or: powershell -ExecutionPolicy Bypass -File helpers\\setup-ssh.ps1 -KeysOnly -MigrateWrongKeys");
        }

        return new CheckItem(id, title, CheckState.Ok,
            "sshd will read " + effective + " (" + source + ").");
    }

    /// <summary>
    /// sshd's Match Group administrators uses the account's group membership,
    /// not the current process token. A UAC-filtered administrator token omits
    /// Administrators from <see cref="WindowsIdentity.Groups"/> (it is present
    /// only as deny-only) and fails WindowsPrincipal.IsInRole(Administrator),
    /// so those APIs would miss the usual Windows case and fail to warn about
    /// keys left in ~/.ssh/authorized_keys.
    /// </summary>
    private static bool IsBuiltinAdministratorsMember(WindowsIdentity identity)
    {
        var name = identity.Name;
        if (string.IsNullOrEmpty(name)) name = Environment.UserName;
        var slash = name.LastIndexOf('\\');
        var sam = slash >= 0 ? name[(slash + 1)..] : name;
        if (NetUserIsLocalAdministratorsMember(sam)) return true;

        // Fallback: the filtered token still carries Administrators as deny-only.
        try
        {
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            if (identity.Groups is not null)
            {
                foreach (var g in identity.Groups)
                {
                    try
                    {
                        if (admins.Equals(g.Translate(typeof(SecurityIdentifier)))) return true;
                    }
                    catch { /* skip untranslatable */ }
                }
            }
        }
        catch { /* ignore and try the raw token */ }
        return TokenHasAdministratorsSid(identity);
    }

    private const int LgIncludeIndirect = 1;
    private const uint MaxPreferredLength = 0xFFFFFFFF;
    private const int TokenGroupsClass = 2;

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserGetLocalGroups(
        string? serverName, string userName, int level, int flags,
        out IntPtr buf, uint prefMaxLen, out int entriesRead, out int totalEntries);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LocalGroupUsersInfo0
    {
        public string? Name;
    }

    private static bool NetUserIsLocalAdministratorsMember(string sam)
    {
        if (string.IsNullOrEmpty(sam)) return false;
        var buf = IntPtr.Zero;
        try
        {
            var rc = NetUserGetLocalGroups(null, sam, 0, LgIncludeIndirect, out buf,
                MaxPreferredLength, out var read, out _);
            if (rc != 0 || buf == IntPtr.Zero || read <= 0) return false;
            var size = Marshal.SizeOf<LocalGroupUsersInfo0>();
            for (var i = 0; i < read; i++)
            {
                var info = Marshal.PtrToStructure<LocalGroupUsersInfo0>(buf + (i * size));
                var group = info.Name;
                if (string.IsNullOrEmpty(group)) continue;
                if (group.Equals("Administrators", StringComparison.OrdinalIgnoreCase) ||
                    group.EndsWith(@"\Administrators", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch { return false; }
        finally
        {
            if (buf != IntPtr.Zero) NetApiBufferFree(buf);
        }
        return false;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle, int tokenInformationClass,
        IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    private static bool TokenHasAdministratorsSid(WindowsIdentity identity)
    {
        try
        {
            var handle = identity.AccessToken;
            if (handle.IsInvalid) return false;
            GetTokenInformation(handle.DangerousGetHandle(), TokenGroupsClass, IntPtr.Zero, 0, out var needed);
            if (needed <= 0) return false;
            var buf = Marshal.AllocHGlobal(needed);
            try
            {
                if (!GetTokenInformation(handle.DangerousGetHandle(), TokenGroupsClass, buf, needed, out needed))
                    return false;
                var count = Marshal.ReadInt32(buf);
                // TOKEN_GROUPS: DWORD GroupCount, then SID_AND_ATTRIBUTES Groups[].
                var first = buf + IntPtr.Size;
                var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                var itemSize = Marshal.SizeOf<SidAndAttributes>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<SidAndAttributes>(first + (i * itemSize));
                    if (item.Sid == IntPtr.Zero) continue;
                    try
                    {
                        if (admins.Equals(new SecurityIdentifier(item.Sid))) return true;
                    }
                    catch { /* skip */ }
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch { return false; }
        return false;
    }

    private static bool FileHasPublicKeyLine(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                if (line.StartsWith("ssh-ed25519 ", StringComparison.Ordinal) ||
                    line.StartsWith("ssh-rsa ", StringComparison.Ordinal) ||
                    line.StartsWith("ecdsa-sha2-", StringComparison.Ordinal) ||
                    line.StartsWith("sk-ssh-", StringComparison.Ordinal) ||
                    line.StartsWith("sk-ecdsa-", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        catch { /* unreadable is treated as no key here */ }
        return false;
    }

    private readonly record struct ParsedKeyFile(string Path, string Source);

    private static ParsedKeyFile ParseEffectiveAuthorizedKeys(string configPath, string profile, bool isAdmin, string userFile)
    {
        var globalPaths = new[] { ".ssh/authorized_keys" };
        var hadGlobal = false;
        string[]? matchPaths = null;
        var matchSource = "sshd_config Match";
        var inMatch = false;
        var matchApplies = false;
        if (File.Exists(configPath))
        {
            foreach (var raw in File.ReadAllLines(configPath))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var hash = line.IndexOf('#');
                if (hash > 0) line = line[..hash].TrimEnd();
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                if (parts[0].Equals("Match", StringComparison.OrdinalIgnoreCase))
                {
                    inMatch = true;
                    matchApplies = MatchApplies(parts.Skip(1).ToArray(), isAdmin);
                    if (matchApplies)
                    {
                        matchSource = "sshd_config Match " + string.Join(" ", parts.Skip(1));
                    }
                    continue;
                }
                if (!parts[0].Equals("AuthorizedKeysFile", StringComparison.OrdinalIgnoreCase) || parts.Length < 2)
                {
                    continue;
                }
                var paths = parts.Skip(1).ToArray();
                if (!inMatch)
                {
                    hadGlobal = true;
                    globalPaths = paths;
                }
                else if (matchApplies)
                {
                    matchPaths = paths;
                }
            }
        }

        string source;
        string[] rawPaths;
        if (matchPaths is not null)
        {
            rawPaths = matchPaths;
            source = matchSource;
        }
        else if (hadGlobal)
        {
            rawPaths = globalPaths;
            source = "sshd_config AuthorizedKeysFile";
        }
        else
        {
            rawPaths = globalPaths;
            source = "OpenSSH default (.ssh/authorized_keys)";
        }

        var expanded = ExpandSshdPath(rawPaths[0], profile);
        return new ParsedKeyFile(expanded, source);
    }

    private static bool MatchApplies(string[] tokens, bool isAdmin)
    {
        for (var i = 0; i + 1 < tokens.Length; i += 2)
        {
            var kind = tokens[i];
            var value = tokens[i + 1];
            if (kind.Equals("Group", StringComparison.OrdinalIgnoreCase))
            {
                if (value.Equals("administrators", StringComparison.OrdinalIgnoreCase) ||
                    value.Equals("Administrators", StringComparison.OrdinalIgnoreCase))
                {
                    if (!isAdmin) return false;
                }
            }
            else if (kind.Equals("User", StringComparison.OrdinalIgnoreCase))
            {
                var sam = Environment.UserName;
                if (value != "*" && !value.Equals(sam, StringComparison.OrdinalIgnoreCase)) return false;
            }
        }
        return tokens.Length >= 2;
    }

    private static string ExpandSshdPath(string token, string profile)
    {
        var t = token.Trim().Trim('"').Trim('\'');
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(programData)) t = t.Replace("__PROGRAMDATA__", programData);
        if (!string.IsNullOrEmpty(programFiles)) t = t.Replace("__PROGRAMFILES__", programFiles);
        t = t.Replace('/', Path.DirectorySeparatorChar);
        if (t.StartsWith('~'))
        {
            var rest = t.TrimStart('~').TrimStart('\\', '/');
            t = string.IsNullOrEmpty(rest) ? profile : Path.Combine(profile, rest);
        }
        else if (!Path.IsPathRooted(t))
        {
            t = Path.Combine(profile, t);
        }
        try { return Path.GetFullPath(t); }
        catch { return t; }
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
