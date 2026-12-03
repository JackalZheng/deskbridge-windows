# DeskBridge for Windows

An unofficial desktop app for [Muse](https://muse.ai) (Meta's personal AI agent) on Windows, plus a local **bridge** that lets your Muse work on your own PC — manage files, run programs and scripts, drive DaVinci Resolve, and help in Adobe Express — over a private network that only you control.

Meta ships Muse apps for Mac, iOS, and Android, but (as of December 2026) there is no official Windows app. Windows users get the web app only, and the web app can't touch your local files or programs. This project fills that gap.

> **Works with Muse (Meta). Not affiliated with Meta.** This is a community project. It is also *not* for Muse Code (Meta's separate terminal coding agent) — this is for the personal Muse agent.

## Credits / origin

DeskBridge is a renamed, independently maintained fork of [Muse Desktop for Windows](https://github.com/treshepard/muse-desktop-windows) by [Tré Shepard](https://www.youtube.com/@ShepardBrosFilms) (Shepard Bros Films). The upstream project is MIT-licensed. Tré's original work, including the v2.3.1 release this tree starts from, is the foundation; see [LICENSE](LICENSE) for both copyright notices.

The original project was created by Tré Shepard utilizing Muse, Meta's personal AI agent, under Tré's direction, testing, and review.

## Download

Pre-built **DeskBridge** releases will appear on this repository's [Releases](https://github.com/JackalZheng/deskbridge-windows/releases) page (a single zip, no installer). There is no DeskBridge release yet.

Until then, you can:

- Build from source (see [SETUP.md](SETUP.md#build-from-source)). On an x64 PC such as a typical Intel/AMD Windows laptop, publish with `-r win-x64`.
- Use the last upstream prebuild, [v2.3.1 of Muse Desktop for Windows](https://github.com/treshepard/muse-desktop-windows/releases/tag/v2.3.1). That zip is **Windows on ARM64** only (`Muse.exe`), and is the upstream product name, not DeskBridge.

The prebuilt binaries are unsigned. After you download a zip or build the exe, check the SHA-256 yourself and compare it with the hash published alongside the release (when one exists):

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
   - **Firewall** — do **not** allow the app on public or all private networks. The bridge currently listens on *every* network interface on port 8765. See the security warning below and [SETUP.md](SETUP.md).

## Security — read this before enabling the bridge

The bridge deliberately gives your Muse broad control of the PC it runs on: files, programs, and app automation. That is the point of the project, and it means the safety model matters.

- **The listener is wider than it should be.** The bridge binds with `TcpListener(IPAddress.Any, 8765)`: it accepts connections on all interfaces (Wi-Fi, Ethernet, localhost, Tailscale), not only the tailnet. This is a known issue; tightening the bind is on the [roadmap](BRIDGE.md#known-issues--roadmap). Until that ships, restrict Windows Firewall so TCP port **8765** is allowed only from the Tailscale CGNAT range `100.64.0.0/10`. Loopback (`127.0.0.1`) is not filtered by Windows Firewall, so the recommended SSH-on-localhost path keeps working. Never port-forward 8765 or expose it to the internet. Commands are in [SETUP.md](SETUP.md).
- **The token is the keys.** Treat `%LocalAppData%\DeskBridge\bridge-token.txt` like a password. Share it with your Muse through a secure channel, never in plain chat or a screenshot. `/exec/*` is full remote execution on this PC once a caller has the token.
- **Pause is real.** If anything looks off, tray → Pause bridge (or close the app) stops all calls immediately, and the audit log shows everything that ran.
- You are responsible for what you ask your agent to do with it. Start with read-only tasks (organize, report) before destructive ones.

## Quick start

- **Just the app:** download or build, unzip, run, sign in. The bridge stays idle until you set it up, but port 8765 is already listening — apply the firewall rule above even if you are not using the bridge yet.
- **The bridge:** follow [SETUP.md](SETUP.md) (~10 minutes, with your Muse helping). [BRIDGE.md](BRIDGE.md) documents the design, the exact endpoint list, request examples, and status codes.

If you previously ran Muse Desktop for Windows, DeskBridge copies `%LocalAppData%\MuseDesktop` to `%LocalAppData%\DeskBridge` once on first launch (token, log, window position, WebView2 sign-in). The old folder is left in place as a backup. Details are in [SETUP.md](SETUP.md#data-folder).

## Documentation

- [SETUP.md](SETUP.md) — Tailscale, the SSH route, firewall, Resolve, Express, building from source
- [BRIDGE.md](BRIDGE.md) — bridge design, endpoints, examples, status codes, known limits, roadmap
- [lua/README.md](lua/README.md) — DaVinci Resolve Free-edition Lua scripts
- [CHANGELOG.md](CHANGELOG.md)

## License

MIT — see [LICENSE](LICENSE). Use it, fork it, improve it. If you build something cool with it, a shout-out to Shepard Bros Films is appreciated but not required.
