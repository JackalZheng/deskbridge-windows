# Security

DeskBridge runs a small HTTP/JSON API inside a desktop app so that an AI agent (your Muse) can work on your PC. That is remote control by design, so this file spells out what the app protects, what it does not, and how to report a problem.

## Reporting a vulnerability

Please do **not** open a public issue for a security problem. Use GitHub's private vulnerability reporting on this repository (**Security → Report a vulnerability**). If that button is not available, open a public issue that says only "security contact needed" and no details, and the maintainer will arrange a private channel.

Include the version (`/health` → `data.version`), what you did, and what happened. There is no bug bounty.

## Threat model

**Who is trusted.** The Windows user who runs DeskBridge, and anyone who holds the bridge token. The token is equivalent to a remote shell running as that user.

**Who is not trusted.** Other devices on the same Wi-Fi/LAN, other devices on the tailnet that do not hold the token, web pages open in any browser on the PC, other local Windows users, and anything that can only send unauthenticated requests.

**Out of scope.** An attacker who already runs code as the same Windows user (they can read the token file and the WebView2 profile anyway), a compromised Tailscale account, and physical access to an unlocked PC.

## What is protected (2.5.0)

| Area | Protection |
| --- | --- |
| Network exposure | Listens only on `127.0.0.1` and the machine's own Tailscale IPv4 addresses (`100.64.0.0/10`). It does **not** bind `0.0.0.0`. Tailscale addresses are re-scanned every 30 s. Connections from any peer outside loopback or `100.64.0.0/10` are dropped, so a firewall rule is no longer needed to keep the LAN out (it is still good defence in depth). There is no LAN opt-in. |
| Authentication | `Authorization: Bearer <token>` on everything except `/health`. 256-bit random token. Compared in constant time (SHA-256 of both sides, then `CryptographicOperations.FixedTimeEquals`). |
| Brute force | 10 failed attempts from one peer within 60 s lock that peer out for 60 s (HTTP 429, even with the right token). `/health` stays available. |
| Browser attacks (CSRF, DNS rebinding) | Any request with an `Origin` or `Sec-Fetch-*` header is refused with 403. The `Host` header must be `localhost`, this machine's name, or a loopback/Tailscale IP literal. Only GET and POST are accepted; `OPTIONS` gets 405, and no CORS headers are ever sent, so a web page cannot read responses. |
| Request abuse | Header block: 32 KB, 100 lines, 15 s total deadline (slowloris). Authentication happens before any body is read; bodies are capped at 64 MB with a 120 s deadline. `Transfer-Encoding` is refused. At most 32 concurrent connections. |
| Token at rest | `bridge-token.txt` is restricted to the current user and SYSTEM. The token is never written to the audit log (only a fingerprint) and Bridge status shows a fingerprint, not the token. **Copy token** clears the clipboard after 60 s if it still holds the token. |
| Audit log | Every call is logged with time, peer IP, route, status and a summary of the call (paths, process names, window titles; free-form payloads such as script text and file contents are logged by length only). Rotated at 10 MB, 5 archives kept. |
| Command construction | Resolve helper is started with an argument list (no shell string), the action name must match `^[a-z][a-z0-9_]{0,63}$`, and its temp files live in a per-call GUID folder under `%TEMP%\DeskBridge` that is deleted afterwards. `/files/reveal` rejects paths containing `"`. |
| Unzip | `/files/unzip` validates each entry (no absolute paths, drive letters, `..` or alternate data streams), and caps entries (100,000) and expanded size (10 GB). |
| WebView2 windows | DevTools, host objects and web messaging are off. `file:` and `ftp:` navigation is cancelled. Pop-ups open only for http(s). |
| Migration | The one-time `MuseDesktop` → `DeskBridge` copy skips symlinks and junctions. |
| Repository hygiene | `.gitignore` excludes the token, audit logs and `.env` files. |

## Setup helpers (2.6.0)

- **One-click SSH setup.** The Setup window's *Set up Muse connection…* button starts `helpers\setup-ssh.ps1` with a UAC prompt. Before the prompt, a dialog shows the script's full path. The script only installs/starts OpenSSH Server, adds a Tailscale-only firewall rule (and disables the default any-source rule), and appends one syntactically validated public key (no `command=` or other option prefixes are accepted) to the authorized-keys file with a restrictive ACL. It never reads or sends the bridge token.
- **Start with Windows** is a per-user `HKCU\...\Run` value, off by default, removed by unticking the box. No administrator rights.
- **`settings.json`** in the data folder holds one flag (setup window already shown); no secrets.

## By design and residual risks

These are deliberate or not worth the behaviour change. Know them before you give anyone the token.

1. **The token is full control.** `/exec/run`, `/exec/powershell`, `/files/*`, `/apps/launch`, `/files/open`, `/ui/*`, screenshots and `/resolve/queue-script` act with your Windows user's rights, with no path sandbox. `/files/*` follows symlinks and accepts UNC paths, so a caller can make the PC authenticate to another host (NTLM leak). `/resolve/queue-script` writes a script into Resolve's Scripts folder. Anyone holding the token can do all of this.
2. **No TLS.** Traffic over the tailnet is encrypted by Tailscale (WireGuard); on loopback it never leaves the PC. Do not add a port-forward or another tunnel that carries it in the clear.
3. **`/health` is unauthenticated** and discloses that DeskBridge is running, its version, and whether it is paused. It is also reachable by any local process.
4. **Local processes.** The bridge listens on loopback, so any process on the PC can attempt requests; they still need the token. On a PC with several Windows users, the token file protects it from other accounts, but a user who can read another user's session memory is out of scope.
5. **Tailscale address changes** (for example after reconnecting) are picked up within 30 s, not instantly.
6. **Clipboard history.** If Windows clipboard history (Win+V) or a clipboard manager is on, it may keep a copy of the token after the 60 s auto-clear. Turn it off or clear it.
7. **Main window is a general browser.** The main window loads muse.ai and can navigate anywhere; its sign-in profile is shared with whatever it opens. It has no host objects or web messaging, and browser pages cannot call the bridge (Origin check), but do not browse untrusted sites in it.
8. **Single instance is not enforced.** A second copy cannot bind port 8765 while the first holds it; an old copy built before 2.5.0 still listens on all interfaces until it is closed. Quit old copies after upgrading.
9. **WebView2 SDK.** The project references `Microsoft.Web.WebView2` 1.0.4370.26 (current at the 2.5.0 release). The *runtime* still updates itself through Windows, which is what matters for browser fixes.
10. **Unsigned builds.** Releases are not code-signed; verify hashes of downloads (see README).
11. **The setup script runs elevated from the app folder.** If that folder is writable by your normal user (a download in `Downloads`, a folder on another drive), malware running as you could replace `setup-ssh.ps1` and gain administrator rights the next time you click the button. Keep DeskBridge in a folder only you control and that malware cannot already write to, or install it under `Program Files`; the confirmation dialog shows the path so you can check it.
12. **Start with Windows** stores the path of the exe; whoever can change that registry value or the exe runs code at your sign-in. That is the same trust boundary as the token file (anything running as you).

## Operating advice

- Prefer the SSH-on-localhost route in [SETUP.md](SETUP.md) so the token never leaves the PC.
- Rotate the token (delete `bridge-token.txt` while the app is closed) if it may have been exposed.
- Keep **Pause bridge** handy. Review `bridge-log.jsonl` after the first sessions.
- Run your agent with read-only tasks first.
- Never expose port 8765 to the internet.

## Environment variables

- `DESKBRIDGE_DATA_DIR` — use another data folder (token, log, profiles). The one-time MuseDesktop migration is skipped. Intended for tests and portable setups.
- `DESKBRIDGE_PORT` — listen on a port from 1024 to 65535 instead of 8765, for a second copy or a test run.
