<a id="security"></a>

# 安全性 / Security

DeskBridge 在桌面 app 裡執行一個小型 HTTP/JSON API，讓 AI 代理（你的 Muse）可以在你的電腦上工作。這在設計上就是遠端控制，所以本文件會清楚說明這個 app 保護了什麼、沒有保護什麼，以及如何回報問題。

DeskBridge runs a small HTTP/JSON API inside a desktop app so that an AI agent (your Muse) can work on your PC. That is remote control by design, so this file spells out what the app protects, what it does not, and how to report a problem.

<a id="reporting-a-vulnerability"></a>

## 回報安全漏洞 / Reporting a vulnerability

安全問題請**不要**開公開的 issue。請使用本 repo 的 GitHub 私人漏洞回報功能（**Security → Report a vulnerability**）。如果沒有這個按鈕，請開一個只寫「security contact needed」、不含任何細節的公開 issue，維護者會安排私下聯絡的管道。

請附上版本（`/health` → `data.version`）、你做了什麼，以及發生了什麼。本專案沒有漏洞獎金。

Please do **not** open a public issue for a security problem. Use GitHub's private vulnerability reporting on this repository (**Security → Report a vulnerability**). If that button is not available, open a public issue that says only "security contact needed" and no details, and the maintainer will arrange a private channel.

Include the version (`/health` → `data.version`), what you did, and what happened. There is no bug bounty.

<a id="threat-model"></a>

## 威脅模型 / Threat model

**受信任的對象。** 執行 DeskBridge 的 Windows 使用者，以及任何持有 bridge token 的人。token 等同於以該使用者身分執行的遠端 shell。

**不受信任的對象。** 同一個 Wi-Fi／區域網路上的其他裝置、tailnet 上沒有 token 的其他裝置、這台電腦上任何瀏覽器中開啟的網頁、其他本機 Windows 使用者，以及任何只能送出未經驗證請求的東西。

**不在範圍內。** 已經能以同一個 Windows 使用者身分執行程式碼的攻擊者（他們本來就能讀取 token 檔案和 WebView2 設定檔）、遭入侵的 Tailscale 帳戶，以及能實際接觸未鎖定電腦的人。

**Who is trusted.** The Windows user who runs DeskBridge, and anyone who holds the bridge token. The token is equivalent to a remote shell running as that user.

**Who is not trusted.** Other devices on the same Wi-Fi/LAN, other devices on the tailnet that do not hold the token, web pages open in any browser on the PC, other local Windows users, and anything that can only send unauthenticated requests.

**Out of scope.** An attacker who already runs code as the same Windows user (they can read the token file and the WebView2 profile anyway), a compromised Tailscale account, and physical access to an unlocked PC.

<a id="what-is-protected-250"></a>

## 受保護的範圍（2.5.0） / What is protected (2.5.0)

| 項目 | 保護措施 |
| --- | --- |
| 網路暴露 | 只監聽 `127.0.0.1` 和這台機器自己的 Tailscale IPv4 位址（`100.64.0.0/10`），**不會**綁定 `0.0.0.0`。每 30 秒重新掃描 Tailscale 位址。來自本機迴路或 `100.64.0.0/10` 以外的任何連線都會被丟棄，所以不再需要防火牆規則來擋住區域網路（但作為多一層防護仍然不錯）。沒有開放區域網路的選項。 |
| 驗證 | 除了 `/health` 以外，所有請求都需要 `Authorization: Bearer <token>`。token 是 256 位元的隨機值，以固定時間比對（兩邊先做 SHA-256，再用 `CryptographicOperations.FixedTimeEquals`）。 |
| 暴力破解 | 同一個來源在 60 秒內失敗 10 次，會被鎖定 60 秒（HTTP 429，即使 token 正確也一樣）。`/health` 仍可使用。 |
| 瀏覽器攻擊（CSRF、DNS rebinding） | 任何帶有 `Origin` 或 `Sec-Fetch-*` 標頭的請求都會以 403 拒絕。`Host` 標頭必須是 `localhost`、這台機器的名稱，或本機迴路／Tailscale 的 IP 字面值。只接受 GET 和 POST；`OPTIONS` 會得到 405，而且從不送出 CORS 標頭，所以網頁無法讀取回應。 |
| 請求濫用 | 標頭區塊：32 KB、100 行、總計 15 秒期限（防 slowloris）。在讀取任何內文之前就先驗證；內文上限 64 MB，期限 120 秒。拒絕 `Transfer-Encoding`。最多 32 個同時連線。 |
| 靜態存放的 token | `bridge-token.txt` 只限目前使用者和 SYSTEM 存取。token 從不寫入稽核記錄（只寫指紋），Bridge status 也只顯示指紋，不顯示 token。**Copy token** 會在 60 秒後，若剪貼簿仍是該 token 就清除它。 |
| 稽核記錄 | 每個呼叫都會記錄時間、來源 IP、路由、狀態和呼叫摘要（路徑、程序名稱、視窗標題；腳本內容和檔案內容等自由格式的資料只記錄長度）。達 10 MB 時輪替，保留 5 份封存。 |
| 指令組成 | Resolve helper 以引數清單啟動（不用 shell 字串），動作名稱必須符合 `^[a-z][a-z0-9_]{0,63}$`，暫存檔放在 `%TEMP%\DeskBridge` 底下每次呼叫專用的 GUID 資料夾，用完即刪除。`/files/reveal` 會拒絕含有 `"` 的路徑。 |
| 解壓縮 | `/files/unzip` 會驗證每個項目（不允許絕對路徑、磁碟機代號、`..` 或替代資料流），並限制項目數（100,000）和解壓後大小（10 GB）。 |
| WebView2 視窗 | DevTools、host objects 和 web messaging 都關閉。`file:` 和 `ftp:` 導覽會被取消。彈出視窗只允許 http(s)。 |
| 移轉 | 一次性的 `MuseDesktop` → `DeskBridge` 複製會略過符號連結和 junction。 |
| Repo 衛生 | `.gitignore` 排除了 token、稽核記錄和 `.env` 檔案。 |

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

<a id="setup-helpers-260"></a>

## 設定輔助工具（2.6.0） / Setup helpers (2.6.0)

- **一鍵設定 SSH。** Setup 視窗的 *Set up Muse connection…* 按鈕會透過 UAC 提示啟動 `helpers\setup-ssh.ps1`。在提示出現前，會有對話方塊顯示腳本的完整路徑。腳本只會安裝／啟動 OpenSSH Server、新增只允許 Tailscale 的防火牆規則（並停用預設允許任何來源的規則），以及把一把經過語法驗證的公開金鑰（不接受 `command=` 或其他選項前綴）附加到權限受限的 authorized-keys 檔案。它從不讀取或傳送 bridge token。
- **Start with Windows** 是每位使用者各自的 `HKCU\...\Run` 值，預設關閉，取消勾選即移除。不需要系統管理員權限。
- 資料夾中的 **`settings.json`** 只存一個旗標（Setup 視窗是否已顯示過）；不含任何機密。

- **One-click SSH setup.** The Setup window's *Set up Muse connection…* button starts `helpers\setup-ssh.ps1` with a UAC prompt. Before the prompt, a dialog shows the script's full path. The script only installs/starts OpenSSH Server, adds a Tailscale-only firewall rule (and disables the default any-source rule), and appends one syntactically validated public key (no `command=` or other option prefixes are accepted) to the authorized-keys file with a restrictive ACL. It never reads or sends the bridge token.
- **Start with Windows** is a per-user `HKCU\...\Run` value, off by default, removed by unticking the box. No administrator rights.
- **`settings.json`** in the data folder holds one flag (setup window already shown); no secrets.

<a id="by-design-and-residual-risks"></a>

## 刻意的設計與剩餘風險 / By design and residual risks

以下是刻意保留的設計，或不值得為此改變行為的項目。把 token 交給任何人之前，請先了解這些。

1. **token 就是完整控制權。** `/exec/run`、`/exec/powershell`、`/files/*`、`/apps/launch`、`/files/open`、`/ui/*`、螢幕截圖和 `/resolve/queue-script` 都以你的 Windows 使用者權限執行，沒有路徑沙箱。`/files/*` 會跟隨符號連結並接受 UNC 路徑，所以呼叫端可以讓這台電腦向其他主機進行驗證（NTLM 外洩）。`/resolve/queue-script` 會把腳本寫進 Resolve 的 Scripts 資料夾。任何持有 token 的人都能做到以上所有事。
2. **沒有 TLS。** tailnet 上的流量由 Tailscale（WireGuard）加密；本機迴路上的流量從不離開這台電腦。不要新增連接埠轉送或其他會以明文傳送它的通道。
3. **`/health` 不需要驗證**，會透露 DeskBridge 正在執行、它的版本，以及是否已暫停。本機任何程序也都能存取它。
4. **本機程序。** bridge 監聽本機迴路，所以這台電腦上的任何程序都能嘗試送出請求；但它們仍然需要 token。在有多個 Windows 使用者的電腦上，token 檔案能防止其他帳戶讀取，但能讀取其他使用者工作階段記憶體的使用者不在範圍內。
5. **Tailscale 位址變更**（例如重新連線後）會在 30 秒內套用，不是立即生效。
6. **剪貼簿歷程記錄。** 如果開啟了 Windows 剪貼簿歷程記錄（Win+V）或剪貼簿管理工具，60 秒自動清除之後，它們可能仍留有 token 的副本。請關閉或清除它們。
7. **主視窗是一般用途的瀏覽器。** 主視窗載入 muse.ai，可以導覽到任何地方；它的登入設定檔會和它開啟的任何網頁共用。它沒有 host objects 或 web messaging，網頁也無法呼叫 bridge（有 Origin 檢查），但請不要用它瀏覽不受信任的網站。
8. **沒有強制單一執行個體。** 第一份副本佔用連接埠 8765 時，第二份無法綁定；但 2.5.0 之前建置的舊副本在關閉之前仍會監聽所有網路介面。升級後請結束舊副本。
9. **WebView2 SDK。** 專案參照 `Microsoft.Web.WebView2` 1.0.4370.26（2.5.0 發佈時的最新版）。*執行階段（runtime）*仍會透過 Windows 自行更新，而瀏覽器的修正靠的是它。
10. **未簽章的版本。** 發佈的版本沒有程式碼簽章；請驗證下載檔案的雜湊值（請見 README）。
11. **設定腳本會從 app 資料夾以提升的權限執行。** 如果那個資料夾你的一般使用者可以寫入（例如放在 `Downloads` 的下載檔、其他磁碟機上的資料夾），以你的身分執行的惡意程式就可能替換 `setup-ssh.ps1`，在你下次按按鈕時取得系統管理員權限。請把 DeskBridge 放在只有你能控制、惡意程式無法事先寫入的資料夾，或安裝在 `Program Files` 底下；確認對話方塊會顯示路徑，方便你檢查。
12. **Start with Windows** 會儲存 exe 的路徑；能修改那個登錄值或那個 exe 的人，就能在你登入時執行程式碼。這和 token 檔案的信任邊界相同（任何以你的身分執行的東西）。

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

<a id="operating-advice"></a>

## 操作建議 / Operating advice

- 優先使用 [SETUP.md](SETUP.md) 中在 localhost 上透過 SSH 的方式，讓 token 從不離開這台電腦。
- 如果 token 可能已外洩，請輪替 token（在 app 關閉時刪除 `bridge-token.txt`）。
- 隨時準備好 **Pause bridge**。最初幾次使用後，檢查 `bridge-log.jsonl`。
- 先讓你的代理執行唯讀的工作。
- 絕對不要把連接埠 8765 暴露到網際網路上。

- Prefer the SSH-on-localhost route in [SETUP.md](SETUP.md) so the token never leaves the PC.
- Rotate the token (delete `bridge-token.txt` while the app is closed) if it may have been exposed.
- Keep **Pause bridge** handy. Review `bridge-log.jsonl` after the first sessions.
- Run your agent with read-only tasks first.
- Never expose port 8765 to the internet.

<a id="environment-variables"></a>

## 環境變數 / Environment variables

- `DESKBRIDGE_DATA_DIR`：改用其他資料夾（token、記錄、設定檔）。會略過一次性的 MuseDesktop 移轉。用於測試和可攜式安裝。
- `DESKBRIDGE_PORT`：改為監聽 1024 到 65535 之間的連接埠，而不是 8765，用於第二份副本或測試執行。

- `DESKBRIDGE_DATA_DIR` — use another data folder (token, log, profiles). The one-time MuseDesktop migration is skipped. Intended for tests and portable setups.
- `DESKBRIDGE_PORT` — listen on a port from 1024 to 65535 instead of 8765, for a second copy or a test run.
