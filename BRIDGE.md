# DeskBridge — design

A small HTTP/JSON API that lives **inside** the DeskBridge desktop app and lets your Muse work on the PC the app runs on: manage all files, run programs, drive DaVinci Resolve, and work in Adobe Express.

DeskBridge works with Muse (Meta). It is not affiliated with Meta.

## Architecture

- The bridge is part of `DeskBridge.exe` — a raw `TcpListener` HTTP/JSON API on **port 8765** (no HttpListener URL-ACL admin hassle). It starts with the app and is controlled from the tray icon: status, pause/resume, open log, quit.
- **Bind address:** `127.0.0.1` always, plus every Tailscale IPv4 address (`100.64.0.0/10`) found on the PC; it never binds `0.0.0.0`. Tailscale addresses are re-scanned every 30 s, and `/info` and Bridge status list the addresses actually in use. Connections from any peer outside loopback or `100.64.0.0/10` are closed immediately. There is no LAN opt-in. See [SECURITY.md](SECURITY.md).
- **Auth:** every call except `/health` requires `Authorization: Bearer <token>`. The comparison is constant-time (both sides are hashed with SHA-256, then `CryptographicOperations.FixedTimeEquals`). The token is generated on first run (256-bit random) and stored in `%LocalAppData%\DeskBridge\bridge-token.txt`, readable by your Windows user and SYSTEM only. Bridge status shows a fingerprint, not the token; **Copy token** clears the clipboard after 60 s. After 10 failed attempts from one peer within 60 s, that peer gets `429` for 60 s, even with the right token. (If you are upgrading from Muse Desktop, see [SETUP.md — Data folder](SETUP.md#data-folder).)
- **Audit:** every call is appended to `bridge-log.jsonl` in the same folder with the peer address, route, status and a summary of the call. Free-form payloads (script text, file contents) are logged by length, never verbatim. Auth failures carry a machine-readable reason (`no_token`, `surrogate_received`, `token_mismatch`) and SHA-256 token *fingerprints* (never the token itself). The log rotates at 10 MB and keeps 5 archives (`bridge-log.jsonl.1` … `.5`).
- **Pause:** when paused, everything except `/health` returns `423`.
- **Browser protections:** only `GET` and `POST` are accepted (`OPTIONS` gets `405`; no CORS headers are ever sent). A request carrying an `Origin` or `Sec-Fetch-*` header is refused with `403`, and so is a `Host` header other than `localhost`, this machine's name, or a loopback/Tailscale IP. This blocks CSRF and DNS rebinding from web pages; ordinary clients (curl, PowerShell, Python, SSH) send none of these headers and are unaffected.
- **Request limits:** headers 32 KB / 100 lines and a 15 s deadline for the whole header block; bodies up to 64 MB with a 120 s deadline, read only after the caller is authenticated; `Transfer-Encoding` is refused; at most 32 concurrent connections. `DESKBRIDGE_PORT` (1024–65535) changes the port and `DESKBRIDGE_DATA_DIR` the data folder.
- **Trailing slashes** are stripped (`/health/` is `/health`). An empty path is treated as `/health`.
- **Destructive calls** (permanent delete, kill process) require `"confirm": true` in the JSON body. If it is missing or not the JSON boolean `true`, the bridge returns **HTTP 400** with an error message (see [Status codes](#status-codes)). Default file removal is the Recycle Bin.

Successful responses look like `{"ok":true,"data": ... }`. Failures look like `{"ok":false,"error":"..."}`.

## How your Muse reaches it

The intended network is a **private Tailscale tailnet** — no public internet exposure, no port forwarding. The bind enforces this: only loopback and Tailscale addresses are listened on, and other peers are refused.

The reliable calling pattern (learned the hard way): connect to the PC over **SSH through the tailnet**, read the token from its file *on the PC*, and call `http://127.0.0.1:8765` locally. Some credential proxies fail to substitute stored bearer tokens on tunneled HTTP requests, which shows up in the log as a `surrogate_received` auth failure; the SSH route makes the token never leave the machine. See [SETUP.md](SETUP.md).

## Endpoints

Routes below are taken from the `switch` tables in `BridgeServer.cs` and `BridgeApps.cs`. There are no `/files/read` or `/files/write` routes; those names in earlier docs were wrong.

**Status**

- `GET /health` — no auth; liveness. `data` is `{ bridge, version, running, paused }`. `bridge` is `"deskbridge"` (it was `"muse"` in 2.3.1). `version` is the assembly version (2.5.0).
- `GET /info` — auth required. Machine name, user, OS, arch, port, Tailscale addresses, well-known folders, drive list, Resolve detection, Express detection. Does not include the token.
- `POST /log` — recent audit-log lines. Optional JSON field `count` (integer, default 50).

**Files (all drives)**

JSON field names are as implemented. Paths are ordinary Windows paths in a `path` / `from` / `to` / `root` string field.

- `/files/list` — `{ "path": "C:\\Users" }` (capped at 2000 entries)
- `/files/stat` — `{ "path": "..." }`
- `/files/search` — `{ "root": "...", "pattern": "*", "max": 200 }` (`pattern` and `max` optional)
- `/files/read-text` — `{ "path": "..." }` → `data.text`. 25 MB cap.
- `/files/read-base64` — `{ "path": "..." }` → `data.base64`. 25 MB cap.
- `/files/write-text` — `{ "path": "...", "text": "..." }`
- `/files/write-base64` — `{ "path": "...", "base64": "..." }`
- `/files/mkdir` — `{ "path": "..." }`
- `/files/copy`, `/files/move` — `{ "from": "...", "to": "...", "overwrite": false }`
- `/files/zip`, `/files/unzip` — `{ "from": "...", "to": "...", "overwrite": false }`
- `/files/trash` — Recycle Bin, `{ "path": "..." }`
- `/files/delete` — permanent, `{ "path": "...", "confirm": true }`
- `/files/hash` — SHA-256, `{ "path": "..." }`
- `/files/open`, `/files/reveal` — `{ "path": "..." }`

**Exec**

- `/exec/run` — any program with args; stdout/stderr captured, timeout, working dir
- `/exec/powershell` — a PowerShell script block
- This is the universal fallback: winget installs, Windows settings, ffmpeg, and so on. A caller who has the token can run anything the signed-in Windows user can run.

**Apps, windows, screen**

- `/apps/list`, `/apps/launch`, `/apps/focus`, `/apps/close`, `/apps/kill` (`/apps/kill` needs `"confirm": true`)
- `/screen/screenshot` — PNG of the desktop

**UI automation** (for apps with no API)

- `/ui/windows`, `/ui/tree` — window list and UIA control-tree snapshots
- `/ui/click`, `/ui/type`, `/ui/key` — invoke/set-value patterns, or coordinates and SendKeys
- `/ui/set-text` — set an element's value via `ValuePattern`

**DaVinci Resolve**

- `/resolve/detect` — install path, edition, version from `Resolve.exe`
- `/resolve/launch`
- `/resolve/python` — runs the bundled `helpers/resolve_helper.py` (Studio external-scripting route): projects, media pool import/bins, timelines create/append clips, markers, LUT/CDL apply, render queue add/start/status. Body includes `action` and optional `params`.
- `/resolve/queue-script` — writes a script into Resolve's Utility scripts folder as `MuseRun.lua` or `MuseRun.py` (that filename is unchanged so a script already on the menu still works). Body: `{ "kind": "lua"|"python", "code": "..." }` (`kind` defaults to `lua`). Run it from **Workspace → Scripts → MuseRun**.

**Adobe Express**

- Express has no desktop app or API (web/PWA only, Adobe-confirmed), so:
- `/express/launch` — opens the bridge-owned WebView2 Express window (or other modes)
- `/express/detect`, `/express/eval` — inspect and script that window
- `/express/window-info` — ready flag, URL, title, visibility
- plus `/apps/*` UI automation against an installed Express PWA, and full file handling around it

**Unknown routes** return HTTP 404 (`unknown endpoint: …`).

## Examples

Replace the token with the contents of `%LocalAppData%\DeskBridge\bridge-token.txt`. These assume DeskBridge is running on the same PC (the SSH-on-localhost path).

**Health (no auth)**

```powershell
curl.exe -s http://127.0.0.1:8765/health
# or:
Invoke-RestMethod http://127.0.0.1:8765/health
```

A successful body looks like:

```json
{"ok":true,"data":{"bridge":"deskbridge","version":"2.5.0","running":true,"paused":false}}
```

**Info (auth required)**

```powershell
$token = (Get-Content "$env:LOCALAPPDATA\DeskBridge\bridge-token.txt" -Raw).Trim()
$headers = @{ Authorization = "Bearer $token" }
Invoke-RestMethod -Uri http://127.0.0.1:8765/info -Headers $headers
```

```powershell
curl.exe -s -H "Authorization: Bearer $token" http://127.0.0.1:8765/info
```

**List a folder**

```powershell
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8765/files/list `
    -Headers $headers -ContentType 'application/json' `
    -Body '{"path":"C:\\Users"}'
```

```powershell
curl.exe -s -H "Authorization: Bearer $token" -H "Content-Type: application/json" `
    -d "{\"path\":\"C:\\\\Users\"}" http://127.0.0.1:8765/files/list
```

**Permanent delete without confirm (expected 400)**

```powershell
try {
    Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8765/files/delete `
        -Headers $headers -ContentType 'application/json' `
        -Body '{"path":"C:\\temp\\example.txt"}'
} catch {
    $_.Exception.Response.StatusCode.value__
    # 400
    # body: {"ok":false,"error":"permanent delete requires \"confirm\": true in the request"}
}
```

## Status codes

Derived from `Preflight` / `Execute` / `WriteResponse` / `RequireConfirm` in `BridgeServer.cs`. The JSON body is always `{"ok":true,"data":...}` or `{"ok":false,"error":"..."}`.

| HTTP | When |
| --- | --- |
| 200 | The route ran. `/health` returns 200 for any allowed request, including while paused. |
| 400 | A `BridgeException` with the default status, or any other thrown `Exception`. This includes missing JSON fields (`missing string field: …`), not-found paths, the 25 MB read cap, unsafe zip entries, and **missing `"confirm": true`**. Also malformed requests and `Transfer-Encoding`. |
| 401 | Auth failed. The HTTP message is always `missing or wrong bridge token`. The specific category (`no_token`, `surrogate_received`, `token_mismatch`) is written only to the audit log and the status window. |
| 403 | The request carries `Origin` or `Sec-Fetch-*` headers (`browser-originated requests are not allowed`), or its `Host` header is not `localhost`, the machine name, or a loopback/Tailscale IP. Checked before authentication, `/health` included. |
| 404 | No matching route: `unknown endpoint: /…`. |
| 405 | Any method other than GET or POST (including `OPTIONS`). |
| 413 | `Content-Length` over 64 MB (authenticated callers only; unauthenticated callers get 401 first). |
| 423 | The bridge is paused (every path except `/health`). |
| 429 | The peer is locked out after repeated auth failures; the message says how many seconds to wait. |
| 431 | The header block is too large (over 32 KB or 100 lines). |

**No HTTP response at all:** connections from peers outside loopback / `100.64.0.0/10`, header blocks that do not finish within 15 s, and bodies that stall beyond their deadline are closed without a status line.

Invalid JSON in the body is not rejected up front: the body is left unparsed (`req.Json` is null) and routes that need a field then fail with 400 `missing string field: …`.

## Known limits

- Resolve's scripting API (any edition) cannot build primary grades/curves/qualifiers, trim or move clips already on a timeline, or add speed ramps. The workflow that works: your Muse assembles timelines and applies looks; grades spread via the **hero-grade pattern** (a human grades one clip; the script copies it). This is the canonical statement of those limits; other docs link here rather than repeating them.
- The bridge can only act while the app is running and unpaused — by design.

## Known issues / roadmap

Fixed in 2.5.0: the all-interfaces bind, the non-constant-time token compare, the unrotated audit log, missing request limits, and browser (CSRF / DNS-rebinding) access. What remains is listed in [SECURITY.md](SECURITY.md#by-design-and-residual-risks); in short:

- **A token holder has full control** of the PC as your Windows user (`/exec/*`, `/files/*` with no path sandbox, UNC paths).
- **No TLS** (Tailscale encrypts the tailnet leg).
- **No single-instance guard.**
- **Windows clipboard history** may keep a copy of the token after **Copy token**.
- **WebView2 SDK package** (1.0.2903.40) is older than the current release; the runtime itself updates through Windows.
