<a id="changelog"></a>

# 更新記錄 / Changelog

## 2.6.2 — 2026-12-03

更快看出 Muse 為什麼無法透過 SSH 登入，也更難把金鑰放錯檔案。當公開金鑰放在 `~/.ssh/authorized_keys`，但 sshd 實際讀取的是 `administrators_authorized_keys` 時（Windows 系統管理員的常見情況），Setup 視窗現在會發出警告。

Faster to see why Muse cannot log in over SSH, and harder to put the key in the wrong file. The Setup window now warns when a public key sits in `~/.ssh/authorized_keys` but sshd will actually read `administrators_authorized_keys` (the usual case for a Windows administrator).

<a id="changed"></a>

### 變更 / Changed

- **`helpers/setup-ssh.ps1` 用和 sshd 相同的方式選擇 authorized_keys 檔案：** 它會解析 `sshd_config`（包括 `Match Group administrators`），寫入那個路徑，而不是只靠群組成員身分猜測。
- **放錯檔案的金鑰：** 如果在 sshd 不會為這個帳戶讀取的檔案中找到公開金鑰，腳本會發出警告、只列出指紋，並可以把它們複製到實際生效的檔案（`-MigrateWrongKeys`，或透過提示）。原檔從不會被自動刪除。Setup 視窗和 `--setup-report` 會顯示同樣的警告。Setup 檢查使用的是帳戶的 Administrators 成員身分（不是經 UAC 篩選的 token），所以即使 DeskBridge 沒有以提升的權限執行，仍會顯示警告。
- **驗證：** 寫入之後，腳本會回報 sshd 是否會讀取那個檔案、金鑰指紋，以及 ACL 是否符合 OpenSSH 的要求（`administrators_authorized_keys` 只限 Administrators + SYSTEM；使用者檔案不得讓其他人有寫入權限）。只有在你傳入私密金鑰路徑時，選用的本機迴路自我測試（`-IdentityFile`）才會執行 `ssh -o BatchMode=yes -o PreferredAuthentications=publickey`；從不讀取 Muse 的私密金鑰。
- **要在 Muse 中填寫的內容：** Host（來自 `tailscale ip -4` 的 Tailscale IPv4）、Port 22、Username（Windows 帳戶名稱）和金鑰指紋。會警告 Username 欄位不能包含公開金鑰。
- **`-Diagnose`：** 唯讀報告，內容包括實際生效的金鑰檔、放錯檔案的金鑰，以及最近的 OpenSSH/Operational 事件（被貼成使用者名稱的金鑰、在驗證前就關閉的連線、成功的公開金鑰登入）。只印出指紋，從不印出完整金鑰。

- **`helpers/setup-ssh.ps1` chooses the authorized_keys file the way sshd does:** it parses `sshd_config`, including `Match Group administrators`, and writes to that path instead of guessing from group membership alone.
- **Wrong-file keys:** if public keys are found in a file sshd will not read for this account, the script warns, lists fingerprints only, and can copy them to the effective file (`-MigrateWrongKeys`, or a prompt). The original file is never deleted automatically. The Setup window and `--setup-report` show the same warning. The Setup check uses the account's Administrators membership (not the UAC-filtered token), so the warning still appears when DeskBridge is not elevated.
- **Verification:** after writing, the script reports whether sshd will read that file, the key fingerprints, and whether the ACL matches what OpenSSH requires (Administrators + SYSTEM only on `administrators_authorized_keys`; no write access for others on a user file). An optional loopback self-test (`-IdentityFile`) runs `ssh -o BatchMode=yes -o PreferredAuthentications=publickey` only when you pass a private-key path; Muse's private key is never read.
- **What to enter in Muse:** Host (Tailscale IPv4 from `tailscale ip -4`), Port 22, Username (the Windows account name), and the key fingerprint. Warns that the Username field must not contain a public key.
- **`-Diagnose`:** read-only report of the effective key file, wrong-file keys, and recent OpenSSH/Operational events (a key pasted as the username, connections closed before authentication, successful public-key logins). Prints fingerprints, never whole keys.

## 2.6.1 — 2026-12-03

更快、更安全的 `helpers/setup-ssh.ps1`。Setup 視窗的流程不變；這是它啟動的腳本。

Faster, safer `helpers/setup-ssh.ps1`. The Setup window flow is the same; this is the script it launches.

<a id="changed-1"></a>

### 變更 / Changed

- **防火牆檢查：** 一次查完所有規則（使用 Windows Firewall COM API，或在允許使用時批次執行 `Get-NetFirewallPortFilter`／`Get-NetFirewallAddressFilter`），而不是每條規則各查一次，並隱藏 PowerShell 進度列。把 `100.64.0.0/255.192.0.0` 視為和 `100.64.0.0/10` 相同的 Tailscale 範圍。其他已啟用、開放 TCP 22 的輸入 Allow 規則（包括 `Any` 和涵蓋 22 的連接埠範圍）會列在表格中，只發出警告；第三方規則仍不會被自動停用。查詢失敗時會回報，腳本會繼續執行，不變更那些規則。
- **防火牆變更：** DeskBridge 只允許 Tailscale 的規則會先就地建立或更新並經過驗證，才停用預設的 `OpenSSH-Server-In-TCP` 規則，所以即使腳本中斷，也不會在沒有這條 Tailscale 限定規則的情況下讓連接埠 22 對任何位址開放。已經正確的規則不會被更動。`-DryRun`／`-WhatIf` 仍然不做任何變更。
- **OpenSSH 安裝：** 先檢查 `sshd.exe` 和 `sshd` 服務。只有在找不到時，才執行較慢的 Features on Demand 查詢。進度訊息會說明 Windows Update／Features on Demand 失敗或離線安裝的情況，並提供備援方式（`winget install Microsoft.OpenSSH.Preview` 或「設定 -> 選用功能」）。服務只在還沒執行時才啟動；不會重新啟動。
- **SSH 金鑰：** 接受 `-PublicKey`、`-PublicKeyFile` 或剪貼簿（`-Clipboard`，互動執行時若剪貼簿裡已經有公開金鑰也會自動使用）。拒絕私密金鑰和 PEM 區塊。附加前先備份現有的 authorized_keys 檔案。顯示金鑰指紋（`ssh-keygen -lf`），從不顯示金鑰本身，並在已安裝 `sshd` 時執行 `sshd -t`。仍會去除重複、以不含 BOM 的 UTF-8 寫入，並保留檔案原本的換行字元。系統管理員仍使用 `administrators_authorized_keys`，ACL 為 Administrators+SYSTEM。

- **Firewall check:** looks up rules in one pass (Windows Firewall COM API, or `Get-NetFirewallPortFilter` / `Get-NetFirewallAddressFilter` in bulk when those cmdlets are permitted) instead of once per rule, and hides the PowerShell progress bar. It treats `100.64.0.0/255.192.0.0` as the same Tailscale range as `100.64.0.0/10`. Other enabled inbound Allow rules that open TCP 22 (including `Any` and port ranges that cover 22) are listed in a table and only warned about; third-party rules are still not disabled automatically. A failed query is reported and the script continues without changing those rules.
- **Firewall changes:** the DeskBridge Tailscale-only rule is created or updated in place and verified before the default `OpenSSH-Server-In-TCP` rule is disabled, so interrupting the script cannot leave port 22 open to any address without that Tailscale-only rule. An already-correct rule is left alone. `-DryRun` / `-WhatIf` still change nothing.
- **OpenSSH install:** checks for `sshd.exe` and the `sshd` service first. The slower Features on Demand query runs only when those are missing. Progress messages explain a Windows Update / Features on Demand failure or offline install, with a fallback (`winget install Microsoft.OpenSSH.Preview` or Settings -> Optional features). The service is started only when it is not already running; it is not restarted.
- **SSH key:** accepts `-PublicKey`, `-PublicKeyFile`, or the clipboard (`-Clipboard`, and automatically on interactive runs when the clipboard already holds a public key). Rejects private keys and PEM blocks. Backs up the existing authorized_keys file before appending. Shows the key fingerprint (`ssh-keygen -lf`), never the key itself, and runs `sshd -t` when `sshd` is installed. Still dedupes, writes UTF-8 without BOM, and keeps the file's existing line endings. Administrators still get `administrators_authorized_keys` with an Administrators+SYSTEM ACL.

## 2.6.0 — 2026-12-03

設定步驟變短了：新增 Setup 視窗、一鍵 SSH 輔助工具，以及選用的隨 Windows 啟動。移除 Adobe Express。關閉視窗改為縮到系統匣，而不是結束程式。除了移除的 `/express/*` 路由之外，bridge 端點沒有變更。

Setup gets shorter: a Setup window, a one-click SSH helper, and an optional start with Windows. Adobe Express is gone. Closing the window hides to the tray instead of quitting. No bridge endpoint changes apart from the removed `/express/*` routes.

<a id="added"></a>

### 新增 / Added

- **Setup 視窗**（第一次啟動、系統匣 → *Setup…*、Bridge status → *Setup…*）：檢查 Tailscale 是否已安裝並連線、bridge 是否正在監聽，以及 OpenSSH Server 是否正在執行，並提供按鈕開啟 Tailscale 下載頁面和設定 Muse 連線。它只在第一次啟動時顯示一次（`settings.json`），開啟期間會自動更新。
- **`helpers/setup-ssh.ps1`**，從 Setup 視窗以提升的權限啟動（一次 UAC 提示）：如果沒有 OpenSSH Server 就安裝、把 sshd 設為自動並啟動它、建立防火牆規則 `DeskBridge sshd (Tailscale only)`（來自 `100.64.0.0/10` 的 TCP 22；只有在預設的 `OpenSSH-Server-In-TCP` 規則允許任何位址時才停用它，並會告知），並把一把經過驗證的公開金鑰加入 `administrators_authorized_keys`（系統管理員，搭配 sshd 相容的 ACL）或 `~/.ssh/authorized_keys`，不會重複。可重複執行（idempotent）；`-DryRun`／`-WhatIf` 不做任何變更；`-PublicKey` 和 `-NoPrompt` 可供腳本化使用。
- Bridge status 中的 **Start with Windows** 核取方塊：每位使用者各自的 `HKCU\...\Run` 值 `DeskBridge` = `"<exe>" --minimized`。預設關閉。
- `--minimized`：在系統匣啟動，bridge 執行中且不開啟視窗；系統匣 → *Open DeskBridge window* 可以顯示視窗。
- **關閉時縮到系統匣：** 視窗的關閉按鈕（和 Alt+F4）會把 DeskBridge 縮到系統匣；bridge 會繼續運作。會顯示一次性的通知氣球說明這一點。要結束程式，請使用系統匣選單的 *Quit DeskBridge*，或關機／登出 Windows。按兩下系統匣圖示，或選 *Open DeskBridge window*，即可還原視窗。
- 不開啟視窗、供腳本和測試使用的命令列輔助功能：`--autostart on|off|status`、`--setup-report FILE`、`--setup-snapshot FILE.png`。
- SECURITY.md 新增關於提升權限輔助工具和自動啟動值的說明；SETUP.md 和 README 改以 Setup 視窗為主，手動步驟保留作為備援。

- **Setup window** (first start, tray → *Setup…*, Bridge status → *Setup…*): checks that Tailscale is installed and connected, that the bridge is listening and that OpenSSH Server is running, with buttons to open the Tailscale download page and to set up the Muse connection. It is shown once on the first start (`settings.json`) and refreshes while open.
- **`helpers/setup-ssh.ps1`**, started elevated from the Setup window (one UAC prompt): installs OpenSSH Server if missing, sets sshd to Automatic and starts it, creates the firewall rule `DeskBridge sshd (Tailscale only)` (TCP 22 from `100.64.0.0/10`; disables the default `OpenSSH-Server-In-TCP` rule only if it allows any address, and says so), and adds one validated public key to `administrators_authorized_keys` (admins, with an sshd-compatible ACL) or `~/.ssh/authorized_keys`, without duplicates. Idempotent; `-DryRun` / `-WhatIf` changes nothing; `-PublicKey` and `-NoPrompt` allow scripted use.
- **Start with Windows** checkbox in Bridge status: a per-user `HKCU\...\Run` value `DeskBridge` = `"<exe>" --minimized`. Off by default.
- `--minimized`: start in the tray with the bridge running and no window; tray → *Open DeskBridge window* shows it.
- **Close to tray:** the window's close button (and Alt+F4) hides DeskBridge to the system tray; the bridge keeps running. A one-time balloon tip explains this. To quit, use the tray menu's *Quit DeskBridge*, or shut down / sign out of Windows. Double-click the tray icon, or choose *Open DeskBridge window*, to restore it.
- Command-line helpers that open no window, for scripts and tests: `--autostart on|off|status`, `--setup-report FILE`, `--setup-snapshot FILE.png`.
- SECURITY.md notes on the elevated helper and the autostart value; SETUP.md and README lead with the Setup window and keep the manual steps as a fallback.

<a id="removed"></a>

### 移除 / Removed

- Adobe Express 整合：app 內的 Express 視窗（`ExpressForm`）、`/express/detect`、`/express/launch`、`/express/eval` 和 `/express/window-info` 路由、系統匣項目和側邊欄按鈕，以及 `/info` 中的 Express 偵測。這些 `/express/*` 路由現在會回傳一般的未知端點 404。Muse 主視窗、針對它的 WebGuard 強化，以及通用的 `/ui/*` 自動化都保留。

- Adobe Express integration: the in-app Express window (`ExpressForm`), the `/express/detect`, `/express/launch`, `/express/eval` and `/express/window-info` routes, the tray item and sidebar button, and Express detection in `/info`. Those `/express/*` routes now return the normal unknown-endpoint 404. The main Muse window, WebGuard hardening for it, and generic `/ui/*` automation remain.

## 2.5.0 — 2026-12-03

安全強化版本。對呼叫端而言有變化的行為：bridge 不再回應區域網路、拒絕來自瀏覽器的請求，過大或過慢的請求會被切斷。一般用戶端（curl、PowerShell、在 localhost 上透過 SSH）不受影響。請見 [SECURITY.md](SECURITY.md)。

Security hardening release. Behaviour that changes for callers: the bridge no longer answers on the LAN, requests from browsers are refused, and oversize or slow requests are cut off. Normal clients (curl, PowerShell, SSH-on-localhost) are unaffected. See [SECURITY.md](SECURITY.md).

<a id="security"></a>

### 安全性 / Security

- **監聽：** 綁定 `127.0.0.1` 加上這台電腦的 Tailscale IPv4 位址（`100.64.0.0/10`），而不是 `IPAddress.Any`；每 30 秒重新掃描；拒絕這些範圍以外的來源。Bridge status 會列出綁定的位址。
- **Token：** 以固定時間比對；token 檔案只限目前使用者和 SYSTEM 存取；Bridge status 只顯示指紋；**Copy token** 會在 60 秒後清除剪貼簿。
- **暴力破解：** 60 秒內失敗 10 次，該來源會被鎖定 60 秒（HTTP 429）。
- **瀏覽器：** 帶有 `Origin`／`Sec-Fetch-*` 標頭或非預期 `Host` 的請求會得到 403；只接受 GET 和 POST；不送出 CORS 標頭。
- **請求限制：** 標頭 32 KB／100 行，期限 15 秒；在讀取內文前先驗證；內文上限 64 MB，期限 120 秒；拒絕 `Transfer-Encoding`；最多 32 個同時連線。新增狀態碼 403、405、413、429、431。
- **稽核記錄：** 達 10 MB 時輪替（5 份封存），記錄每個呼叫的來源位址和摘要（自由格式的資料只記錄長度）。
- **檔案：** `/files/unzip` 會驗證每個項目（zip-slip），並限制項目數和解壓後大小；`/files/reveal` 會拒絕路徑中的引號。
- **Resolve helper：** 以引數清單啟動、驗證動作名稱，暫存檔放在每次呼叫專用的 GUID 資料夾，用完即刪除。
- **WebView2：** 關閉 DevTools、host objects 和 web messaging；取消 `file:`／`ftp:` 導覽；彈出視窗只允許 http(s)；`/express/eval` 限 Adobe 頁面、256 KB、60 秒逾時。
- **移轉：** MuseDesktop → DeskBridge 的複製會略過符號連結和 junction。
- `.gitignore` 排除了 token、稽核記錄和 `.env` 檔案。
- `Microsoft.Web.WebView2` 套件從 1.0.2903.40 升級到 1.0.4370.26。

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

<a id="added-1"></a>

### 新增 / Added

- `SECURITY.md`（威脅模型、保護措施、剩餘風險、回報方式）。
- `DESKBRIDGE_DATA_DIR`（替代的資料夾，會略過移轉）和 `DESKBRIDGE_PORT`（1024–65535）。

- `SECURITY.md` (threat model, protections, residual risks, how to report).
- `DESKBRIDGE_DATA_DIR` (alternate data folder, skips migration) and `DESKBRIDGE_PORT` (1024–65535).

<a id="documentation"></a>

### 文件 / Documentation

- 移除「監聽所有網路介面」的警告，以及把防火牆當作修正方式的說明；防火牆規則現在是選用的多一層防護。更新了狀態碼、驗證、記錄和已知問題。

- Removed the "listens on all interfaces" warnings and the firewall-as-fix instructions; the firewall rule is now optional defence in depth. Updated status codes, auth, logging and known issues.

## 2.4.0 — 2026-12-03

在上游 Muse Desktop for Windows 2.3.1 原始碼之上的第一個 DeskBridge 版本。這是一次改名和文件整理；下面提到的綁定位址和 token 比對問題只有記載，尚未修正。

First DeskBridge release on top of the upstream Muse Desktop for Windows 2.3.1 sources. This is a rename and documentation pass; the bind-address and token-compare issues below are documented, not fixed.

<a id="changed-2"></a>

### 變更 / Changed

- 產品名稱改為 DeskBridge。執行檔是 `DeskBridge.exe`。這個 app 可搭配 Muse（Meta）使用，與 Meta 無關。
- 資料夾改為 `%LocalAppData%\DeskBridge`。第一次啟動時，如果這個資料夾不存在而 `%LocalAppData%\MuseDesktop` 存在，app 會把舊資料夾複製一次（token、稽核記錄、視窗設定、WebView2 設定檔）。舊資料夾會保留。
- `/health` 的 `data.bridge` 現在是 `"deskbridge"`（原本是 `"muse"`）。`data.version` 改為從組件讀取（2.4.0），不再使用另一個寫死的字串。
- C# 命名空間仍是 `MuseDesktop`。

- Product name is DeskBridge. The executable is `DeskBridge.exe`. The app works with Muse (Meta) and is not affiliated with Meta.
- Data folder is now `%LocalAppData%\DeskBridge`. On first launch, if that folder does not exist and `%LocalAppData%\MuseDesktop` does, the app copies the old folder once (token, audit log, window settings, WebView2 profiles). The old folder is left in place.
- `/health` `data.bridge` is now `"deskbridge"` (it was `"muse"`). `data.version` is read from the assembly (2.4.0) instead of a second hardcoded string.
- The C# namespace remains `MuseDesktop`.

<a id="documentation-1"></a>

### 文件 / Documentation

- 釐清 bridge 監聽所有網路介面（`IPAddress.Any`，連接埠 8765），並附上針對 `100.64.0.0/10` 的防火牆指令。
- 更正檔案端點名稱（`/files/read-text`、`/files/read-base64`、`/files/write-text`、`/files/write-base64`），並記載 `/ui/set-text`、`/log`、`/resolve/queue-script` 和 `/express/window-info`。
- 新增請求範例，以及根據程式碼整理的狀態碼表。
- 擴充 OpenSSH Server 設定說明（包括 `administrators_authorized_keys` 及其 ACL）。
- 從專案檔移除寫死的 `win-arm64` RuntimeIdentifier。發佈時請加上 `-r win-x64` 或 `-r win-arm64`；直接執行 `dotnet build` 會以你所在的機器為目標。
- Resolve API 的限制統一記載在一處（[BRIDGE.md — Known limits](BRIDGE.md#known-limits)）。

- Clarified that the bridge listens on all interfaces (`IPAddress.Any`, port 8765), with firewall commands for `100.64.0.0/10`.
- Corrected file-endpoint names (`/files/read-text`, `/files/read-base64`, `/files/write-text`, `/files/write-base64`) and documented `/ui/set-text`, `/log`, `/resolve/queue-script`, and `/express/window-info`.
- Added request examples and a status-code table derived from the code.
- Expanded the OpenSSH Server setup (including `administrators_authorized_keys` and its ACL).
- Removed the hardcoded `win-arm64` RuntimeIdentifier from the project file. Pass `-r win-x64` or `-r win-arm64` when publishing; a plain `dotnet build` targets the machine you are on.
- Resolve API limits live in one place ([BRIDGE.md — Known limits](BRIDGE.md#known-limits)).

## 2.3.1 — 2026-11-12 (upstream)

[treshepard/muse-desktop-windows](https://github.com/treshepard/muse-desktop-windows) 的基礎版本，tag 為 `v2.3.1`。DeskBridge 2.4.0 以那個版本的程式碼為起點。請見 [upstream v2.3.1 release](https://github.com/treshepard/muse-desktop-windows/releases/tag/v2.3.1)。

Base release of [treshepard/muse-desktop-windows](https://github.com/treshepard/muse-desktop-windows), tag `v2.3.1`. DeskBridge 2.4.0 starts from that tree. See the [upstream v2.3.1 release](https://github.com/treshepard/muse-desktop-windows/releases/tag/v2.3.1).
