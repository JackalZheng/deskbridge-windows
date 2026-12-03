# DeskBridge — setup

Goal: your Muse, running in Meta's cloud, can work on this PC — files, programs, DaVinci Resolve — over a private network. Nothing is exposed to the public internet. ~10 minutes, done together with your Muse in chat.

The app is **DeskBridge**. It works with Muse (Meta); it is not affiliated with Meta.

## The quick way: the Setup window

Since 2.6.0, DeskBridge walks you through steps 1–3 itself. The **Setup** window opens the first time you start the app. Open it again any time from the tray icon → **Setup…**, or from **Bridge status** → **Setup… (Tailscale, SSH)**.

It shows four checks, each **OK** or **MISSING**:

- Tailscale is installed
- Tailscale is connected (this PC has a `100.x.x.x` address)
- DeskBridge is listening
- OpenSSH Server (sshd) is running

Then:

1. **Get Tailscale…** opens the download page if Tailscale is missing. Install it, sign in, and press **Re-check**.
2. Ask your Muse to join your tailnet (Step 2 below). That part stays manual.
3. **Set up Muse connection…** asks Windows for administrator permission once (UAC) and runs [`helpers/setup-ssh.ps1`](helpers/setup-ssh.ps1). In the window that opens, paste the **public** SSH key your Muse gave you (one line). The script:
   - installs OpenSSH Server if it is missing (it checks for `sshd.exe` and the `sshd` service first; if Windows Update / Features on Demand cannot install it, the script tells you and suggests `winget install Microsoft.OpenSSH.Preview` or Optional features), sets it to start automatically, and starts it only when it is not already running;
   - creates or updates in place the firewall rule `DeskBridge sshd (Tailscale only)`: TCP 22 from `100.64.0.0/10` only, and verifies it before disabling the default `OpenSSH-Server-In-TCP` rule if that rule allows any address. Other rules that open TCP 22 are listed and warned about, not disabled automatically;
   - accepts the Muse public key from the prompt, from `-PublicKey`, from `-PublicKeyFile`, or from the clipboard when you run it interactively. It writes to the file sshd will actually read (parsed from `sshd_config`, including `Match Group administrators`, which is usually `C:\ProgramData\ssh\administrators_authorized_keys` for an administrator). It rejects private keys, shows only the fingerprint, backs up the existing file before adding a key, warns about keys sitting in the unused user file and can copy them (the original is not deleted), checks the file ACL, and checks `sshd -t`. A key already present is not added twice;
   - prints a summary of what to enter in Muse: Host (this PC's Tailscale IPv4), Port 22, Username (the Windows account name only — never paste a public key into Username), and the key fingerprint. `powershell -ExecutionPolicy Bypass -File helpers\setup-ssh.ps1 -Diagnose -NoPrompt` is a read-only report of the same key-file rules and recent OpenSSH log events.

   It is safe to run again. To preview without changing anything: `powershell -ExecutionPolicy Bypass -File helpers\setup-ssh.ps1 -DryRun` (works without administrator rights).

The sections below are the same steps done by hand. Use them if you prefer to, if the Setup window cannot do something on your PC, or to understand what the script does.

### Start with Windows (optional)

In **Bridge status**, tick **Start DeskBridge when I sign in to Windows**. It adds one value, `DeskBridge`, under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (no administrator rights) that starts `DeskBridge.exe --minimized`: the bridge runs from the tray and no window opens. Choose **Open DeskBridge window** in the tray menu when you want the chat. Untick the box to remove the value. It is off by default, and it points at the folder DeskBridge runs from, so tick it again after moving the app.

## Step 1 — Install Tailscale on the PC

- Download from https://tailscale.com/download/windows (pick the ARM64 build if offered; the regular build also works).
- Install, sign in, and leave it running (icon by the clock).

## Step 2 — Connect your Muse's machine to your tailnet

Muse's workspace needs to join the same tailnet. How that works depends on your Muse setup — ask your Muse to join and approve its device in the Tailscale admin console (or via the approval link it sends you). One click.

Then confirm the PC is reachable: open **Bridge status** (tray icon → **Bridge status…**). It lists the bridge addresses — you want to see a `100.x.x.x` Tailscale address, not only `127.0.0.1`. If only `127.0.0.1` shows, Tailscale isn't connected yet; recheck Step 1.

The bridge listens only on `127.0.0.1` and the Tailscale addresses shown there (it refuses other peers), so it is not reachable from your LAN or Wi-Fi. If Tailscale connects later, the new address is picked up within about 30 seconds.

## Step 3 — Hand over the token, the safe way (SSH on localhost)

*Shortcut: the Setup window's **Set up Muse connection…** button does 3a–3c for you (see above). The manual steps follow.*

- The token is in `%LocalAppData%\DeskBridge\bridge-token.txt` (readable only by your Windows user). Bridge status shows just a fingerprint; its **Copy token** button copies the token and clears the clipboard after 60 s. It unlocks the bridge, so **never paste it into plain chat, a screenshot, or a public note**.
- The pattern that works reliably: have your Muse connect to the PC over **SSH through the same tailnet**, read the token from that file *on the PC itself*, and call the bridge at `http://127.0.0.1:8765`. The token never travels.
- Why not just send the token and call the bridge over the tailnet directly? That can work, but some secure-credential proxies fail to substitute stored bearer tokens on tunneled requests — the bridge then reports a `surrogate_received` auth failure in its log even though the token you stored was right. If you hit repeated `auth-fail` entries in `bridge-log.jsonl` with that reason, switch to the SSH route rather than re-sending the token.

### 3a. Install and start OpenSSH Server

In an **elevated** PowerShell (Run as administrator):

```powershell
Get-WindowsCapability -Online | Where-Object Name -like 'OpenSSH*'

# Install the server if State is NotPresent. The name is usually:
Add-WindowsCapability -Online -Name OpenSSH.Server~~~~0.0.1.0

Start-Service sshd
Set-Service -Name sshd -StartupType Automatic
Get-Service sshd
```

Confirm you can SSH to yourself once the key is in place: `ssh <YourWindowsUser>@127.0.0.1`.

### 3b. Install your Muse's public key (`authorized_keys`)

Have your Muse generate an SSH key pair and send you **only the public key** (one line, usually starting with `ssh-ed25519` or `ssh-rsa`).

**If this Windows account is a standard (non-admin) user**, put the key here:

```powershell
# Still as that user:
New-Item -ItemType Directory -Force -Path "$env:USERPROFILE\.ssh" | Out-Null
# Paste the single public-key line into this file (one key per line):
notepad "$env:USERPROFILE\.ssh\authorized_keys"
```

**If this Windows account is in the Administrators group**, `sshd` does *not* read `%USERPROFILE%\.ssh\authorized_keys`. The default `sshd_config` has a `Match Group administrators` block that points at `C:\ProgramData\ssh\administrators_authorized_keys` instead. This is a common gotcha: the key looks correct in `.ssh` and login still fails.

```powershell
# Elevated PowerShell:
$keyFile = 'C:\ProgramData\ssh\administrators_authorized_keys'
# Create the file and paste the public-key line into it:
if (-not (Test-Path $keyFile)) { New-Item -ItemType File -Path $keyFile | Out-Null }
notepad $keyFile

# sshd ignores this file unless its ACL is SYSTEM + Administrators only
# (no inherited Users). Reset inheritance and grant those two:
icacls $keyFile /inheritance:r
icacls $keyFile /grant "SYSTEM:(F)" "BUILTIN\Administrators:(F)"
icacls $keyFile
```

To check whether the current account is an administrator:

```powershell
([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
```

Restart the service after changing keys or ACLs: `Restart-Service sshd`.

### 3c. Restrict sshd's firewall rule to Tailscale

Installing OpenSSH Server typically adds an inbound rule that allows TCP port 22 from *any* address. Limit it to the tailnet:

```powershell
# Elevated PowerShell. See what is already there:
Get-NetFirewallRule -DisplayName '*OpenSSH*' |
    Format-Table Name, DisplayName, Enabled, Direction, Action

# Disable the default any-source rule(s). The well-known name is
# OpenSSH-Server-In-TCP; list first and disable what you actually have:
Get-NetFirewallRule -DisplayName '*OpenSSH*' | Disable-NetFirewallRule

New-NetFirewallRule -DisplayName "OpenSSH (Tailscale only)" `
    -Direction Inbound -Action Allow -Protocol TCP -LocalPort 22 `
    -RemoteAddress 100.64.0.0/10
```

Leave the SSH service itself bound as default; the firewall is what stops non-tailnet clients.

### 3d. Port 8765 (optional extra firewall rule)

Since 2.5.0 the bridge binds only to `127.0.0.1` and Tailscale addresses and drops other peers, so no rule is needed to keep your LAN out. If you want defence in depth, or you ever ran a build older than 2.5.0 (those listened on **all interfaces** until quit), add an allow rule for the tailnet only and disable any earlier "allow this app on private networks" rule:

```powershell
# Elevated PowerShell
New-NetFirewallRule -DisplayName "DeskBridge 8765 (Tailscale only)" `
    -Direction Inbound -Action Allow -Protocol TCP -LocalPort 8765 `
    -RemoteAddress 100.64.0.0/10

# If you already clicked Allow on a Windows Firewall prompt, that rule may
# permit DeskBridge.exe or the older Muse.exe from any private-network address.
# Find it:
Get-NetFirewallRule -Direction Inbound |
    Where-Object { $_.Enabled -eq $true } |
    ForEach-Object {
        $app = ($_ | Get-NetFirewallApplicationFilter).Program
        if ($app -match 'DeskBridge\.exe$|\\Muse\.exe$') {
            [pscustomobject]@{ Name = $_.Name; DisplayName = $_.DisplayName; Program = $app }
        }
    }
# Then, if you want that broader rule off:
# Disable-NetFirewallRule -Name '<Name from above>'
```

Quit any old (pre-2.5.0) DeskBridge or Muse Desktop before starting the new one, and confirm with `Get-NetTCPConnection -LocalPort 8765 -State Listen` that no `0.0.0.0` listener remains.

## Step 4 — DaVinci Resolve (optional)

First, one fact decides the route: your Resolve edition + version (Resolve → Help → About).

- **Studio:** Preferences → System → General → *External scripting using* = **Local**, then restart Resolve. Install Python 3.10–3.12 from python.org (not the Microsoft Store stub). The bridge's bundled `helpers/resolve_helper.py` then drives Resolve live: projects, media import, bins, timelines from clips, markers, LUT/CDL apply, render queue.
- **Free:** external scripting is blocked (since 19.1), so use the in-app route: copy the scripts from this repo's `lua/` folder into
  `%APPDATA%\Blackmagic Design\DaVinci Resolve\Support\Fusion\Scripts\Utility`
  and they appear under **Workspace → Scripts** inside Resolve. They still use the upstream `Muse - …` file names so a copy you already installed keeps working. Your Muse edits the list/path at the top of each script for each job. See [lua/README.md](lua/README.md).

Resolve's scripting API has limits that apply on every edition. Those are documented once in [BRIDGE.md — Known limits](BRIDGE.md#known-limits).

## Safety controls you keep

- **Pause or quit:** tray icon → *Pause bridge*, or tray icon → *Quit DeskBridge*. Pressing the window's X hides it to the tray; the bridge keeps running until you quit.
- **Audit log:** every call is appended to `%LocalAppData%\DeskBridge\bridge-log.jsonl` (with the caller's address and a summary of the call; rotated at 10 MB, 5 archives kept).
- **Token reset:** close the app, delete `bridge-token.txt` in that folder, reopen — a fresh token is generated (your Muse will need the new one).
- **Destructive calls** (permanent delete, kill process) require an explicit `"confirm": true`; if it is missing, the bridge returns **HTTP 400** (not a separate status). Normal file removal goes to the Recycle Bin.

## Data folder

DeskBridge stores the token, audit log, window position, settings (`settings.json`: whether the Setup window has been shown), and WebView2 profiles in:

```
%LocalAppData%\DeskBridge
```

Older unofficial builds used `%LocalAppData%\MuseDesktop`. On first launch, if `DeskBridge` does not exist and `MuseDesktop` does, the app copies the old folder once (it does not move or delete it). The copy skips symlinks and junctions. If the copy fails, DeskBridge starts with a fresh folder and you will need to sign in again and hand over a new token.

Set `DESKBRIDGE_DATA_DIR` to use a different folder (the migration is then skipped), and `DESKBRIDGE_PORT` (1024–65535) to listen on another port, for example to run a test copy beside the real one.

## Build from source

Requires the .NET 8 SDK. The project file is `DeskBridge.csproj`. It does not hardcode a RuntimeIdentifier; pass `-r` to choose the target (this is required for a self-contained publish).

```powershell
git clone https://github.com/JackalZheng/deskbridge-windows.git
cd deskbridge-windows
# x64 (Intel/AMD):
dotnet publish DeskBridge.csproj -c Release -r win-x64 --self-contained
# ARM64 (Snapdragon):
dotnet publish DeskBridge.csproj -c Release -r win-arm64 --self-contained
```

A plain `dotnet build DeskBridge.csproj` without `-r` targets the machine you are building on (on an x64 PC, that is win-x64). Always pass `-r` when you want a specific RID, and when you publish.

Output lands in `bin\Release\net8.0-windows\<rid>\publish\`. The project is a single .NET 8 WinForms app (`Program.cs`, `MainForm.cs`, `SetupForm.cs`, `SetupChecks.cs`, `AppSettings.cs`, `AutoStart.cs`, `BridgeServer.cs`, `BridgeApps.cs`, `GxButton.cs`, `WebGuard.cs`; plus `helpers/`) with no third-party dependencies beyond WebView2.

The C# namespace is still `MuseDesktop` (and `RootNamespace` is unchanged) so this rename would not require a wide, untested refactor. The executable name is `DeskBridge.exe`.

## Troubleshooting

- **Blank window:** check your internet connection, close and reopen the app.
- **Bridge not reachable:** Bridge status should say *running*; check Tailscale is connected on the PC, and that the Tailscale address is listed. Only `127.0.0.1` and Tailscale addresses can connect; a request from your LAN is dropped by design.
- **Auth failures in the log:** see Step 3 — use the SSH route; don't keep re-sending the token. Reasons recorded in the log (never the token itself) are `no_token`, `surrogate_received`, and `token_mismatch`.
- **Setup window shows a red item:** the line under it says what is missing. Fix it, then press **Re-check** (the window also refreshes every few seconds). *Tailscale is connected* turns green once this PC has a `100.x.x.x` address.
- **"Set up Muse connection" did nothing:** the Windows permission prompt was probably declined or hidden behind another window. Click the button again, or run the steps by hand (Step 3).
- **Setup window should open again:** tray icon → **Setup…**.
- **SSH succeeds but key is ignored for an admin account:** you likely edited `%USERPROFILE%\.ssh\authorized_keys` instead of `administrators_authorized_keys`, or the ACL on that file is wrong. Recheck Step 3b.
