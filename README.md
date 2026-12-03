# DeskBridge for Windows

An unofficial desktop app for [Muse](https://muse.ai) (Meta's personal AI agent) on Windows, plus a local **bridge** that lets your Muse work on your own PC — manage files, run programs and scripts, and drive DaVinci Resolve — over a private network that only you control.

Meta ships Muse apps for Mac, iOS, and Android, but (as of December 2026) there is no official Windows app. Windows users get the web app only, and the web app can't touch your local files or programs. This project fills that gap.

> **Works with Muse (Meta). Not affiliated with Meta.** This is a community project. It is also *not* for Muse Code (Meta's separate terminal coding agent) — this is for the personal Muse agent.

![DeskBridge main window: Muse running inside DeskBridge on Windows](docs/screenshot-main.png)

## Credits / origin

DeskBridge is a renamed, independently maintained fork of [Muse Desktop for Windows](https://github.com/treshepard/muse-desktop-windows) by [Tré Shepard](https://www.youtube.com/@ShepardBrosFilms) (Shepard Bros Films). The upstream project is MIT-licensed. Tré's original work, including the v2.3.1 release this tree starts from, is the foundation; see [LICENSE](LICENSE) for both copyright notices.

The original project was created by Tré Shepard utilizing Muse, Meta's personal AI agent, under Tré's direction, testing, and review.

## Download

Pre-built **DeskBridge** releases are on this repository's [Releases](https://github.com/JackalZheng/deskbridge-windows/releases) page (a zip for each architecture, no installer). The current release is [v2.6.0](https://github.com/JackalZheng/deskbridge-windows/releases/tag/v2.6.0).

You can also:

- Build from source (see [SETUP.md](SETUP.md#build-from-source)). The project does not hardcode a RID; publish with `-r win-x64` or `-r win-arm64`.
- Use the last upstream prebuild, [v2.3.1 of Muse Desktop for Windows](https://github.com/treshepard/muse-desktop-windows/releases/tag/v2.3.1). That zip is **Windows on ARM64** only (`Muse.exe`), and is the upstream product name, not DeskBridge.

The prebuilt binaries are unsigned. After you download a zip or build the exe, check the SHA-256 yourself and compare it with the hash published alongside the release:

```powershell
Get-FileHash .\DeskBridge.exe -Algorithm SHA256
# or:
certutil -hashfile .\DeskBridge.exe SHA256
```

To run a build you trust:

1. Unzip it anywhere (for example a `DeskBridge` folder in Documents). Keep the folder together — `DeskBridge.exe` needs its DLLs and the `helpers` folder beside it.
2. Double-click `DeskBridge.exe` and sign in with your Muse account. Sign-in is remembered.
3. First run, expect two Windows prompts:
   - **SmartScreen** ("Windows protected your PC") — the app is unsigned, so click **More info → Run anyway**.
   - **Firewall** — you can click **Cancel**. The bridge listens only on `127.0.0.1` and your Tailscale address, so it needs no inbound firewall rule from public or private networks. See the security notes below and [SECURITY.md](SECURITY.md).

## Security — read this before enabling the bridge

The bridge deliberately gives your Muse broad control of the PC it runs on: files, programs, and app automation. That is the point of the project, and it means the safety model matters.

- **Who can connect.** The bridge binds only to `127.0.0.1` and the PC's own Tailscale addresses (`100.64.0.0/10`), and refuses any other peer, so your LAN and Wi-Fi cannot reach it. Browser pages cannot call it either (requests carrying an `Origin` header, or a foreign `Host`, are refused). Never port-forward 8765 or expose it to the internet. Details and residual risks are in [SECURITY.md](SECURITY.md).
- **The token is the keys.** Treat `%LocalAppData%\DeskBridge\bridge-token.txt` like a password. Bridge status shows only a fingerprint; **Copy token** clears the clipboard after 60 s. Share it with your Muse through a secure channel, never in plain chat or a screenshot. `/exec/*` is full remote execution on this PC once a caller has the token.
- **Pause is real.** If anything looks off, tray → Pause bridge (or tray → Quit DeskBridge) stops all calls immediately, and the audit log shows everything that ran. Pressing the window's X hides DeskBridge to the tray; the bridge stays on until you quit.
- You are responsible for what you ask your agent to do with it. Start with read-only tasks (organize, report) before destructive ones.

## Quick start

- **Just the app:** download or build, unzip, run, sign in. The bridge stays idle until you set it up; it listens on loopback and Tailscale only, and every call except `/health` needs the token.
- **The bridge:** the **Setup** window opens on first start and checks Tailscale, the bridge and OpenSSH Server, with one button to install Tailscale and one (a single Windows permission prompt) to set up SSH for your Muse; see [SETUP.md](SETUP.md) (~10 minutes, with your Muse helping, manual steps included).
- **Start with Windows (optional):** a checkbox in Bridge status starts DeskBridge hidden in the tray when you sign in. [BRIDGE.md](BRIDGE.md) documents the design, the exact endpoint list, request examples, and status codes.
- **Close button:** pressing X (or Alt+F4) hides the window to the system tray; the bridge keeps running. Double-click the tray icon, or choose *Open DeskBridge window*, to bring it back. Choose *Quit DeskBridge* in the tray menu to exit.

If you previously ran Muse Desktop for Windows, DeskBridge copies `%LocalAppData%\MuseDesktop` to `%LocalAppData%\DeskBridge` once on first launch (token, log, window position, WebView2 sign-in). The old folder is left in place as a backup. Details are in [SETUP.md](SETUP.md#data-folder).

## Documentation

- [SETUP.md](SETUP.md) — the Setup window, Tailscale, the SSH route, firewall, Resolve, building from source
- [SECURITY.md](SECURITY.md) — threat model, what is protected, residual risks, how to report a problem
- [BRIDGE.md](BRIDGE.md) — bridge design, endpoints, examples, status codes, known limits, roadmap
- [lua/README.md](lua/README.md) — DaVinci Resolve Free-edition Lua scripts
- [CHANGELOG.md](CHANGELOG.md)

## License

MIT — see [LICENSE](LICENSE). Use it, fork it, improve it. If you build something cool with it, a shout-out to Shepard Bros Films is appreciated but not required.
