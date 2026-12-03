# Changelog

## Unreleased (2.6.0)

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
