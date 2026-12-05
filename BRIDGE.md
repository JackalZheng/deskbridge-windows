<a id="deskbridge--design"></a>

# DeskBridge 設計 / DeskBridge — design

一個存在於 DeskBridge 桌面 app **內部**的小型 HTTP/JSON API，讓你的 Muse 能在執行這個 app 的電腦上工作：管理所有檔案、執行程式，以及操控 DaVinci Resolve。

DeskBridge 可搭配 Muse（Meta）使用，與 Meta 無關。

A small HTTP/JSON API that lives **inside** the DeskBridge desktop app and lets your Muse work on the PC the app runs on: manage all files, run programs, and drive DaVinci Resolve.

DeskBridge works with Muse (Meta). It is not affiliated with Meta.

<a id="architecture"></a>

## 架構 / Architecture

- bridge 是 `DeskBridge.exe` 的一部分：一個直接用 `TcpListener` 實作、位於**連接埠 8765** 的 HTTP/JSON API（不需要處理 HttpListener URL-ACL 的系統管理員設定）。它隨 app 一起啟動，從系統匣圖示控制：狀態、暫停／繼續、開啟記錄、結束。
- **綁定位址：** 一律綁定 `127.0.0.1`，再加上這台電腦上找到的每個 Tailscale IPv4 位址（`100.64.0.0/10`）；從不綁定 `0.0.0.0`。每 30 秒重新掃描 Tailscale 位址，`/info` 和 Bridge status 會列出實際使用中的位址。來自本機迴路或 `100.64.0.0/10` 以外的任何連線都會立即關閉。沒有開放區域網路的選項。請見 [SECURITY.md](SECURITY.md)。
- **驗證：** 除了 `/health` 以外，每個呼叫都需要 `Authorization: Bearer <token>`。比對以固定時間進行（兩邊先用 SHA-256 雜湊，再用 `CryptographicOperations.FixedTimeEquals`）。token 在第一次執行時產生（256 位元隨機值），存放在 `%LocalAppData%\DeskBridge\bridge-token.txt`，只有你的 Windows 使用者和 SYSTEM 能讀取。Bridge status 顯示的是指紋，不是 token；**Copy token** 會在 60 秒後清除剪貼簿。同一個來源在 60 秒內失敗 10 次後，該來源會在 60 秒內一律得到 `429`，即使 token 正確也一樣。（如果你是從 Muse Desktop 升級，請見 [SETUP.md — Data folder](SETUP.md#data-folder)。）
- **稽核：** 每個呼叫都會附加到同一個資料夾的 `bridge-log.jsonl`，包含來源位址、路由、狀態和呼叫摘要。自由格式的資料（腳本內容、檔案內容）只記錄長度，從不逐字記錄。驗證失敗會帶有機器可讀的原因（`no_token`、`surrogate_received`、`token_mismatch`）和 SHA-256 token *指紋*（絕不包含 token 本身）。記錄達 10 MB 時輪替，保留 5 份封存（`bridge-log.jsonl.1` … `.5`）。
- **暫停：** 暫停時，除了 `/health` 以外的所有請求都回傳 `423`。
- **瀏覽器防護：** 只接受 `GET` 和 `POST`（`OPTIONS` 會得到 `405`；從不送出 CORS 標頭）。帶有 `Origin` 或 `Sec-Fetch-*` 標頭的請求會以 `403` 拒絕；`Host` 標頭不是 `localhost`、這台機器的名稱或本機迴路／Tailscale IP 的請求也一樣。這能擋住來自網頁的 CSRF 和 DNS rebinding；一般用戶端（curl、PowerShell、Python、SSH）不會送出這些標頭，不受影響。
- **請求限制：** 標頭 32 KB／100 行，整個標頭區塊限 15 秒；內文最多 64 MB，限 120 秒，而且要在呼叫端通過驗證後才讀取；拒絕 `Transfer-Encoding`；最多 32 個同時連線。`DESKBRIDGE_PORT`（1024–65535）可變更連接埠，`DESKBRIDGE_DATA_DIR` 可變更資料夾。
- **結尾斜線**會被去掉（`/health/` 等同 `/health`）。空的路徑視為 `/health`。
- **破壞性呼叫**（永久刪除、強制結束程序）必須在 JSON 內文中帶上 `"confirm": true`。如果沒有，或它不是 JSON 布林值 `true`，bridge 會回傳 **HTTP 400** 和錯誤訊息（請見 [Status codes](#status-codes)）。預設的檔案刪除會移到資源回收筒。

成功的回應長這樣：`{"ok":true,"data": ... }`。失敗的回應長這樣：`{"ok":false,"error":"..."}`。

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

<a id="how-your-muse-reaches-it"></a>

## 你的 Muse 如何連到它 / How your Muse reaches it

預定的網路是**私人的 Tailscale tailnet**：不對公開網際網路暴露，也不做連接埠轉送。綁定方式強制執行這一點：只監聽本機迴路和 Tailscale 位址，其他來源一律拒絕。

穩定的呼叫方式（吃過苦頭才學到的）：**透過 tailnet 用 SSH** 連到這台電腦，*在這台電腦上*從檔案讀取 token，然後在本機呼叫 `http://127.0.0.1:8765`。有些憑證代理在透過通道轉送的 HTTP 請求上，無法替換已儲存的 bearer token，在記錄中會顯示為 `surrogate_received` 驗證失敗；走 SSH 方式則 token 從不離開這台機器。請見 [SETUP.md](SETUP.md)。

The intended network is a **private Tailscale tailnet** — no public internet exposure, no port forwarding. The bind enforces this: only loopback and Tailscale addresses are listened on, and other peers are refused.

The reliable calling pattern (learned the hard way): connect to the PC over **SSH through the tailnet**, read the token from its file *on the PC*, and call `http://127.0.0.1:8765` locally. Some credential proxies fail to substitute stored bearer tokens on tunneled HTTP requests, which shows up in the log as a `surrogate_received` auth failure; the SSH route makes the token never leave the machine. See [SETUP.md](SETUP.md).

<a id="endpoints"></a>

## 端點 / Endpoints

以下路由取自 `BridgeServer.cs` 和 `BridgeApps.cs` 中的 `switch` 表。沒有 `/files/read` 或 `/files/write` 路由；早期文件中的這些名稱是錯的。

Routes below are taken from the `switch` tables in `BridgeServer.cs` and `BridgeApps.cs`. There are no `/files/read` or `/files/write` routes; those names in earlier docs were wrong.

**狀態 / Status**

- `GET /health`：不需驗證；存活檢查。`data` 是 `{ bridge, version, running, paused }`。`bridge` 是 `"deskbridge"`（在 2.3.1 是 `"muse"`）。`version` 是組件版本（2.6.2）。
- `GET /info`：需要驗證。機器名稱、使用者、作業系統、架構、連接埠、Tailscale 位址、常用資料夾、磁碟機清單、Resolve 偵測結果。不包含 token。
- `POST /log`：最近的稽核記錄行。選填 JSON 欄位 `count`（整數，預設 50）。

- `GET /health` — no auth; liveness. `data` is `{ bridge, version, running, paused }`. `bridge` is `"deskbridge"` (it was `"muse"` in 2.3.1). `version` is the assembly version (2.6.2).
- `GET /info` — auth required. Machine name, user, OS, arch, port, Tailscale addresses, well-known folders, drive list, Resolve detection. Does not include the token.
- `POST /log` — recent audit-log lines. Optional JSON field `count` (integer, default 50).

**檔案（所有磁碟機） / Files (all drives)**

JSON 欄位名稱以實作為準。路徑是一般的 Windows 路徑，放在 `path`／`from`／`to`／`root` 字串欄位中。

- `/files/list`：`{ "path": "C:\\Users" }`（最多 2000 個項目）
- `/files/stat`：`{ "path": "..." }`
- `/files/search`：`{ "root": "...", "pattern": "*", "max": 200 }`（`pattern` 和 `max` 為選填）
- `/files/read-text`：`{ "path": "..." }` → `data.text`。上限 25 MB。
- `/files/read-base64`：`{ "path": "..." }` → `data.base64`。上限 25 MB。
- `/files/write-text`：`{ "path": "...", "text": "..." }`
- `/files/write-base64`：`{ "path": "...", "base64": "..." }`
- `/files/mkdir`：`{ "path": "..." }`
- `/files/copy`、`/files/move`：`{ "from": "...", "to": "...", "overwrite": false }`
- `/files/zip`、`/files/unzip`：`{ "from": "...", "to": "...", "overwrite": false }`
- `/files/trash`：移到資源回收筒，`{ "path": "..." }`
- `/files/delete`：永久刪除，`{ "path": "...", "confirm": true }`
- `/files/hash`：SHA-256，`{ "path": "..." }`
- `/files/open`、`/files/reveal`：`{ "path": "..." }`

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

**執行 / Exec**

- `/exec/run`：執行任何程式並帶入引數；擷取 stdout/stderr，可設定逾時和工作目錄
- `/exec/powershell`：一段 PowerShell 腳本區塊
- 這是萬用的備援方式：winget 安裝、Windows 設定、ffmpeg 等等。持有 token 的呼叫端，可以執行已登入的 Windows 使用者能執行的任何東西。

- `/exec/run` — any program with args; stdout/stderr captured, timeout, working dir
- `/exec/powershell` — a PowerShell script block
- This is the universal fallback: winget installs, Windows settings, ffmpeg, and so on. A caller who has the token can run anything the signed-in Windows user can run.

**App、視窗、螢幕 / Apps, windows, screen**

- `/apps/list`、`/apps/launch`、`/apps/focus`、`/apps/close`、`/apps/kill`（`/apps/kill` 需要 `"confirm": true`）
- `/screen/screenshot`：桌面的 PNG 截圖

**UI 自動化**（給沒有 API 的 app）

- `/ui/windows`、`/ui/tree`：視窗清單和 UIA 控制項樹狀結構快照
- `/ui/click`、`/ui/type`、`/ui/key`：使用 invoke／set-value 模式，或座標和 SendKeys
- `/ui/set-text`：透過 `ValuePattern` 設定元素的值

- `/apps/list`, `/apps/launch`, `/apps/focus`, `/apps/close`, `/apps/kill` (`/apps/kill` needs `"confirm": true`)
- `/screen/screenshot` — PNG of the desktop

**UI automation** (for apps with no API)

- `/ui/windows`, `/ui/tree` — window list and UIA control-tree snapshots
- `/ui/click`, `/ui/type`, `/ui/key` — invoke/set-value patterns, or coordinates and SendKeys
- `/ui/set-text` — set an element's value via `ValuePattern`

**DaVinci Resolve / DaVinci Resolve**

- `/resolve/detect`：從 `Resolve.exe` 取得安裝路徑、版本別和版本號
- `/resolve/launch`
- `/resolve/python`：執行隨附的 `helpers/resolve_helper.py`（Studio 外部腳本方式）：專案、媒體池匯入／素材夾、建立時間軸／附加片段、標記、套用 LUT/CDL、算繪佇列新增／開始／狀態。內文包含 `action` 和選填的 `params`。
- `/resolve/queue-script`：把腳本以 `MuseRun.lua` 或 `MuseRun.py` 寫進 Resolve 的 Utility 腳本資料夾（檔名沒有改，所以選單上已有的腳本仍可使用）。內文：`{ "kind": "lua"|"python", "code": "..." }`（`kind` 預設為 `lua`）。從 **Workspace → Scripts → MuseRun** 執行。

**未知的路由**會回傳 HTTP 404（`unknown endpoint: …`）。以前的 `/express/*` 路由也屬於這一類。

- `/resolve/detect` — install path, edition, version from `Resolve.exe`
- `/resolve/launch`
- `/resolve/python` — runs the bundled `helpers/resolve_helper.py` (Studio external-scripting route): projects, media pool import/bins, timelines create/append clips, markers, LUT/CDL apply, render queue add/start/status. Body includes `action` and optional `params`.
- `/resolve/queue-script` — writes a script into Resolve's Utility scripts folder as `MuseRun.lua` or `MuseRun.py` (that filename is unchanged so a script already on the menu still works). Body: `{ "kind": "lua"|"python", "code": "..." }` (`kind` defaults to `lua`). Run it from **Workspace → Scripts → MuseRun**.

**Unknown routes** return HTTP 404 (`unknown endpoint: …`). The former `/express/*` routes are among them.

<a id="examples"></a>

## 範例 / Examples

把 token 換成 `%LocalAppData%\DeskBridge\bridge-token.txt` 的內容。這些範例假設 DeskBridge 在同一台電腦上執行（在 localhost 上透過 SSH 的方式）。

Replace the token with the contents of `%LocalAppData%\DeskBridge\bridge-token.txt`. These assume DeskBridge is running on the same PC (the SSH-on-localhost path).

**健康檢查（不需驗證） / Health (no auth)**

```powershell
curl.exe -s http://127.0.0.1:8765/health
# or:
Invoke-RestMethod http://127.0.0.1:8765/health
```

成功時的內文長這樣：

```json
{"ok":true,"data":{"bridge":"deskbridge","version":"2.6.2","running":true,"paused":false}}
```

```powershell
curl.exe -s http://127.0.0.1:8765/health
# or:
Invoke-RestMethod http://127.0.0.1:8765/health
```

A successful body looks like:

```json
{"ok":true,"data":{"bridge":"deskbridge","version":"2.6.2","running":true,"paused":false}}
```

**資訊（需要驗證） / Info (auth required)**

```powershell
$token = (Get-Content "$env:LOCALAPPDATA\DeskBridge\bridge-token.txt" -Raw).Trim()
$headers = @{ Authorization = "Bearer $token" }
Invoke-RestMethod -Uri http://127.0.0.1:8765/info -Headers $headers
```

```powershell
curl.exe -s -H "Authorization: Bearer $token" http://127.0.0.1:8765/info
```

**列出資料夾內容 / List a folder**

```powershell
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8765/files/list `
    -Headers $headers -ContentType 'application/json' `
    -Body '{"path":"C:\\Users"}'
```

```powershell
curl.exe -s -H "Authorization: Bearer $token" -H "Content-Type: application/json" `
    -d "{\"path\":\"C:\\\\Users\"}" http://127.0.0.1:8765/files/list
```

**未帶 confirm 的永久刪除（預期回傳 400） / Permanent delete without confirm (expected 400)**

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

<a id="status-codes"></a>

## 狀態碼 / Status codes

依據 `BridgeServer.cs` 中的 `Preflight`／`Execute`／`WriteResponse`／`RequireConfirm` 整理。JSON 內文一律是 `{"ok":true,"data":...}` 或 `{"ok":false,"error":"..."}`。

| HTTP | 時機 |
| --- | --- |
| 200 | 路由已執行。對任何允許的請求，`/health` 都回傳 200，暫停時也一樣。 |
| 400 | 使用預設狀態的 `BridgeException`，或任何其他拋出的 `Exception`。包括缺少 JSON 欄位（`missing string field: …`）、找不到路徑、25 MB 讀取上限、不安全的 zip 項目，以及**缺少 `"confirm": true`**。格式錯誤的請求和 `Transfer-Encoding` 也是。 |
| 401 | 驗證失敗。HTTP 訊息一律是 `missing or wrong bridge token`。具體類別（`no_token`、`surrogate_received`、`token_mismatch`）只寫入稽核記錄和狀態視窗。 |
| 403 | 請求帶有 `Origin` 或 `Sec-Fetch-*` 標頭（`browser-originated requests are not allowed`），或它的 `Host` 標頭不是 `localhost`、機器名稱或本機迴路／Tailscale IP。在驗證之前檢查，`/health` 也包括在內。 |
| 404 | 沒有符合的路由：`unknown endpoint: /…`。 |
| 405 | GET 或 POST 以外的任何方法（包括 `OPTIONS`）。 |
| 413 | `Content-Length` 超過 64 MB（只針對已驗證的呼叫端；未驗證的呼叫端會先得到 401）。 |
| 423 | bridge 已暫停（除了 `/health` 以外的每個路徑）。 |
| 429 | 來源因多次驗證失敗而被鎖定；訊息會說明要等幾秒。 |
| 431 | 標頭區塊太大（超過 32 KB 或 100 行）。 |

**完全沒有 HTTP 回應：** 來自本機迴路／`100.64.0.0/10` 以外來源的連線、15 秒內沒有傳完的標頭區塊，以及超過期限仍停滯的內文，都會直接關閉連線，不回傳狀態行。

內文中的無效 JSON 不會一開始就被拒絕：內文會維持未解析（`req.Json` 為 null），需要欄位的路由接著會以 400 `missing string field: …` 失敗。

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

<a id="known-limits"></a>

## 已知限制 / Known limits

- Resolve 的腳本 API（任何版本）無法建立一級調色／曲線／限定器、無法修剪或移動已在時間軸上的片段，也無法加入變速。可行的工作流程是：由你的 Muse 組合時間軸並套用風格；調色則透過**主片段調色模式**擴散（由人調好一個片段，再由腳本複製）。這裡是這些限制的正式說明；其他文件都連結到這裡，而不重複說明。
- bridge 只能在 app 執行中且未暫停時動作，這是刻意的設計。

- Resolve's scripting API (any edition) cannot build primary grades/curves/qualifiers, trim or move clips already on a timeline, or add speed ramps. The workflow that works: your Muse assembles timelines and applies looks; grades spread via the **hero-grade pattern** (a human grades one clip; the script copies it). This is the canonical statement of those limits; other docs link here rather than repeating them.
- The bridge can only act while the app is running and unpaused — by design.

<a id="known-issues--roadmap"></a>

## 已知問題／開發路線圖 / Known issues / roadmap

已在 2.5.0 修正：綁定所有網路介面、非固定時間的 token 比對、不會輪替的稽核記錄、缺少請求限制，以及瀏覽器（CSRF／DNS rebinding）存取。剩下的問題列在 [SECURITY.md](SECURITY.md#by-design-and-residual-risks)；簡單來說：

- **持有 token 的人擁有這台電腦的完整控制權**，權限等同你的 Windows 使用者（`/exec/*`、沒有路徑沙箱的 `/files/*`、UNC 路徑）。
- **沒有 TLS**（tailnet 那段由 Tailscale 加密）。
- **沒有單一執行個體保護。**
- **Windows 剪貼簿歷程記錄**在使用 **Copy token** 之後，可能仍留有 token 的副本。
- **WebView2 執行階段**透過 Windows 更新；專案參照 SDK 1.0.4370.26。

Fixed in 2.5.0: the all-interfaces bind, the non-constant-time token compare, the unrotated audit log, missing request limits, and browser (CSRF / DNS-rebinding) access. What remains is listed in [SECURITY.md](SECURITY.md#by-design-and-residual-risks); in short:

- **A token holder has full control** of the PC as your Windows user (`/exec/*`, `/files/*` with no path sandbox, UNC paths).
- **No TLS** (Tailscale encrypts the tailnet leg).
- **No single-instance guard.**
- **Windows clipboard history** may keep a copy of the token after **Copy token**.
- **WebView2 runtime** updates through Windows; the project references SDK 1.0.4370.26.
