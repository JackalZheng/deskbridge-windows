# Changelog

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
