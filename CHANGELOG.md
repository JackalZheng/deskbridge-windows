# Changelog
## 2.6.2 — 2026-12-03

Faster to see why Muse cannot log in over SSH, and harder to put the key in the wrong file. The Setup window now warns when a public key sits in `~/.ssh/authorized_keys` but sshd will actually read `administrators_authorized_keys` (the usual case for a Windows administrator).

### Changed

- **`helpers/setup-ssh.ps1` chooses the authorized_keys file the way sshd does:** it parses `sshd_config`, including `Match Group administrators`, and writes to that path instead of guessing from group membership alone.
- **Wrong-file keys:** if public keys are found in a file sshd will not read for this account, the script warns, lists fingerprints only, and can copy them to the effective file (`-MigrateWrongKeys`, or a prompt). The original file is never deleted automatically. The Setup window and `--setup-report` show the same warning. The Setup check uses the account's Administrators membership (not the UAC-filtered token), so the warning still appears when DeskBridge is not elevated.
- **Verification:** after writing, the script reports whether sshd will read that file, the key fingerprints, and whether the ACL matches what OpenSSH requires (Administrators + SYSTEM only on `administrators_authorized_keys`; no write access for others on a user file). An optional loopback self-test (`-IdentityFile`) runs `ssh -o BatchMode=yes -o PreferredAuthentications=publickey` only when you pass a private-key path; Muse's private key is never read.
- **What to enter in Muse:** Host (Tailscale IPv4 from `tailscale ip -4`), Port 22, Username (the Windows account name), and the key fingerprint. Warns that the Username field must not contain a public key.
- **`-Diagnose`:** read-only report of the effective key file, wrong-file keys, and recent OpenSSH/Operational events (a key pasted as the username, connections closed before authentication, successful public-key logins). Prints fingerprints, never whole keys.

## 2.6.1 — 2026-12-03

Faster, safer `helpers/setup-ssh.ps1`. The Setup window flow is the same; this is the script it launches.

### Changed

- **Firewall check:** looks up rules in one pass (Windows Firewall COM API, or `Get-NetFirewallPortFilter` / `Get-NetFirewallAddressFilter` in bulk when those cmdlets are permitted) instead of once per rule, and hides the PowerShell progress bar. It treats `100.64.0.0/255.192.0.0` as the same Tailscale range as `100.64.0.0/10`. Other enabled inbound Allow rules that open TCP 22 (including `Any` and port ranges that cover 22) are listed in a table and only warned about; third-party rules are still not disabled automatically. A failed query is reported and the script continues without changing those rules.
- **Firewall changes:** the DeskBridge Tailscale-only rule is created or updated in place and verified before the default `OpenSSH-Server-In-TCP` rule is disabled, so interrupting the script cannot leave port 22 open to any address without that Tailscale-only rule. An already-correct rule is left alone. `-DryRun` / `-WhatIf` still change nothing.
- **OpenSSH install:** checks for `sshd.exe` and the `sshd` service first. The slower Features on Demand query runs only when those are missing. Progress messages explain a Windows Update / Features on Demand failure or offline install, with a fallback (`winget install Microsoft.OpenSSH.Preview` or Settings -> Optional features). The service is started only when it is not already running; it is not restarted.
- **SSH key:** accepts `-PublicKey`, `-PublicKeyFile`, or the clipboard (`-Clipboard`, and automatically on interactive runs when the clipboard already holds a public key). Rejects private keys and PEM blocks. Backs up the existing authorized_keys file before appending. Shows the key fingerprint (`ssh-keygen -lf`), never the key itself, and runs `sshd -t` when `sshd` is installed. Still dedupes, writes UTF-8 without BOM, and keeps the file's existing line endings. Administrators still get `administrators_authorized_keys` with an Administrators+SYSTEM ACL.

## 2.6.0 — 2026-12-03

Setup gets shorter: a Setup window, a one-click SSH helper, and an optional start with Windows. Adobe Express is gone. Closing the window hides to the tray instead of quitting. No bridge endpoint changes apart from the removed `/express/*` routes.

### Added

- **Setup window** (first start, tray → *Setup…*, Bridge status → *Setup…*): checks that Tailscale is installed and connected, that the bridge is listening and that OpenSSH Server is running, with buttons to open the Tailscale download page and to set up the Muse connection. It is shown once on the first start (`settings.json`) and refreshes while open.
- **`helpers/setup-ssh.ps1`**, started elevated from the Setup window (one UAC prompt): installs OpenSSH Server if missing, sets sshd to Automatic and starts it, creates the firewall rule `DeskBridge sshd (Tailscale only)` (TCP 22 from `100.64.0.0/10`; disables the default `OpenSSH-Server-In-TCP` rule only if it allows any address, and says so), and adds one validated public key to `administrators_authorized_keys` (admins, with an sshd-compatible ACL) or `~/.ssh/authorized_keys`, without duplicates. Idempotent; `-DryRun` / `-WhatIf` changes nothing; `-PublicKey` and `-NoPrompt` allow scripted use.
- **Start with Windows** checkbox in Bridge status: a per-user `HKCU\...\Run` value `DeskBridge` = `"<exe>" --minimized`. Off by default.
- `--minimized`: start in the tray with the bridge running and no window; tray → *Open DeskBridge window* shows it.
- **Close to tray:** the window's close button (and Alt+F4) hides DeskBridge to the system tray; the bridge keeps running. A one-time balloon tip explains this. To quit, use the tray menu's *Quit DeskBridge*, or shut down / sign out of Windows. Double-click the tray icon, or choose *Open DeskBridge window*, to restore it.
- Command-line helpers that open no window, for scripts and tests: `--autostart on|off|status`, `--setup-report FILE`, `--setup-snapshot FILE.png`.
- SECURITY.md notes on the elevated helper and the autostart value; SETUP.md and README lead with the Setup window and keep the manual steps as a fallback.

### Removed

- Adobe Express integration: the in-app Express window (`ExpressForm`), the `/express/detect`, `/express/launch`, `/express/eval` and `/express/window-info` routes, the tray item and sidebar button, and Express detection in `/info`. Those `/express/*` routes now return the normal unknown-endpoint 404. The main Muse window, WebGuard hardening for it, and generic `/ui/*` automation remain.

## 2.5.0 — 2026-12-03

Security hardening release. Behaviour that changes for callers: the bridge no longer answers on the LAN, requests from browsers are refused, and oversize or slow requests are cut off. Normal clients (curl, PowerShell, SSH-on-localhost) are unaffected. See [SECURITY.md](SECURITY.md).

### Security

- **Listener:** binds `127.0.0.1` plus the PC's Tailscale IPv4 addresses (`100.64.0.0/10`) instead of `IPAddress.Any`; re-scans every 30 s; refuses peers outside those ranges. Bridge status lists the bound addresses.
- **Token:** compared in constant time; token file restricted to the current user and SYSTEM; Bridge status shows a fingerprint only; **Copy token** clears the clipboard after 60 s.
- **Brute force:** 10 failures in 60 s lock the peer out for 60 s (HTTP 429).
- **Browsers:** requests with `Origin` / `Sec-Fetch-*` headers or an unexpected `Host` get 403; only GET and POST are accepted; no CORS headers.
- **Request limits:** 32 KB / 100-line headers with a 15 s deadline, authentication before the body is read, 64 MB body cap with a 120 s deadline, `Transfer-Encoding` refused, 32 concurrent connections. New status codes 403, 405, 413, 429, 431.
- **Audit log:** rotates at 10 MB (5 archives), records the peer address and a summary of each call (free-form payloads by length only).
- **Files:** `/files/unzip` validates every entry (zip-slip) and caps entries and expanded size; `/files/reveal` rejects quotes in paths.
- **Resolve helper:** started with an argument list, action name validated, temp files in a per-call GUID folder that is deleted afterwards.
- **WebView2:** DevTools, host objects and web messaging off; `file:`/`ftp:` navigation cancelled; pop-ups only for http(s); `/express/eval` limited to Adobe pages, 256 KB, 60 s timeout.
- **Migration:** the MuseDesktop → DeskBridge copy skips symlinks and junctions.
- `.gitignore` excludes the token, audit logs and `.env` files.
- `Microsoft.Web.WebView2` package raised from 1.0.2903.40 to 1.0.4370.26.

### Added

- `SECURITY.md` (threat model, protections, residual risks, how to report).
- `DESKBRIDGE_DATA_DIR` (alternate data folder, skips migration) and `DESKBRIDGE_PORT` (1024–65535).

### Documentation

- Removed the "listens on all interfaces" warnings and the firewall-as-fix instructions; the firewall rule is now optional defence in depth. Updated status codes, auth, logging and known issues.

## 2.4.0 — 2026-12-03

First DeskBridge release on top of the upstream Muse Desktop for Windows 2.3.1 sources. This is a rename and documentation pass; the bind-address and token-compare issues below are documented, not fixed.

### Changed

- Product name is DeskBridge. The executable is `DeskBridge.exe`. The app works with Muse (Meta) and is not affiliated with Meta.
- Data folder is now `%LocalAppData%\DeskBridge`. On first launch, if that folder does not exist and `%LocalAppData%\MuseDesktop` does, the app copies the old folder once (token, audit log, window settings, WebView2 profiles). The old folder is left in place.
- `/health` `data.bridge` is now `"deskbridge"` (it was `"muse"`). `data.version` is read from the assembly (2.4.0) instead of a second hardcoded string.
- The C# namespace remains `MuseDesktop`.

### Documentation

- Clarified that the bridge listens on all interfaces (`IPAddress.Any`, port 8765), with firewall commands for `100.64.0.0/10`.
- Corrected file-endpoint names (`/files/read-text`, `/files/read-base64`, `/files/write-text`, `/files/write-base64`) and documented `/ui/set-text`, `/log`, `/resolve/queue-script`, and `/express/window-info`.
- Added request examples and a status-code table derived from the code.
- Expanded the OpenSSH Server setup (including `administrators_authorized_keys` and its ACL).
- Removed the hardcoded `win-arm64` RuntimeIdentifier from the project file. Pass `-r win-x64` or `-r win-arm64` when publishing; a plain `dotnet build` targets the machine you are on.
- Resolve API limits live in one place ([BRIDGE.md — Known limits](BRIDGE.md#known-limits)).

## 2.3.1 — 2026-11-12 (upstream)

Base release of [treshepard/muse-desktop-windows](https://github.com/treshepard/muse-desktop-windows), tag `v2.3.1`. DeskBridge 2.4.0 starts from that tree. See the [upstream v2.3.1 release](https://github.com/treshepard/muse-desktop-windows/releases/tag/v2.3.1).
