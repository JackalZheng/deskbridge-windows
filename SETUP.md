<a id="deskbridge--setup"></a>

# DeskBridge 設定 / DeskBridge — setup

目標：讓在 Meta 雲端執行的 Muse，透過私人網路在這台電腦上工作（檔案、程式、DaVinci Resolve），不對公開網際網路暴露任何東西。大約 10 分鐘，在聊天中和你的 Muse 一起完成。

這個 app 叫做 **DeskBridge**。它可搭配 Muse（Meta）使用，與 Meta 無關。

Goal: your Muse, running in Meta's cloud, can work on this PC — files, programs, DaVinci Resolve — over a private network. Nothing is exposed to the public internet. ~10 minutes, done together with your Muse in chat.

The app is **DeskBridge**. It works with Muse (Meta); it is not affiliated with Meta.

<a id="the-quick-way-the-setup-window"></a>

## 快速方式：Setup 視窗 / The quick way: the Setup window

從 2.6.0 起，DeskBridge 會自己帶你完成步驟 1–3。第一次啟動 app 時會開啟 **Setup** 視窗。之後隨時可以從系統匣圖示 → **Setup…**，或從 **Bridge status** → **Setup… (Tailscale, SSH)** 再次開啟。

視窗會顯示四項檢查，每一項顯示 **OK** 或 **MISSING**：

- Tailscale 已安裝
- Tailscale 已連線（這台電腦有 `100.x.x.x` 位址）
- DeskBridge 正在監聽
- OpenSSH Server（sshd）正在執行

接著：

1. 如果還沒裝 Tailscale，**Get Tailscale…** 會開啟下載頁面。安裝、登入，然後按 **Re-check**。
2. 請你的 Muse 加入你的 tailnet（見下方步驟 2）。這一步仍需手動完成。
3. **Set up Muse connection…** 會向 Windows 要求一次系統管理員權限（UAC），並執行 [`helpers/setup-ssh.ps1`](helpers/setup-ssh.ps1)。在開啟的視窗中，貼上你的 Muse 給你的 SSH **公開**金鑰（一行）。這個腳本會：
   - 如果沒有 OpenSSH Server 就安裝（會先檢查 `sshd.exe` 和 `sshd` 服務；如果 Windows Update／Features on Demand 無法安裝，腳本會告訴你，並建議改用 `winget install Microsoft.OpenSSH.Preview` 或「選用功能」），把它設為自動啟動，而且只在它還沒執行時才啟動它；
   - 建立或就地更新防火牆規則 `DeskBridge sshd (Tailscale only)`：只允許來自 `100.64.0.0/10` 的 TCP 22，並在確認這條規則正確後，才停用允許任何位址的預設 `OpenSSH-Server-In-TCP` 規則。其他開放 TCP 22 的規則只會列出並警告，不會自動停用；
   - 互動執行時，可以從提示、`-PublicKey`、`-PublicKeyFile` 或剪貼簿取得 Muse 的公開金鑰。它會寫入 sshd 實際會讀取的檔案（從 `sshd_config` 解析，包括 `Match Group administrators`；系統管理員通常是 `C:\ProgramData\ssh\administrators_authorized_keys`）。它會拒絕私密金鑰、只顯示指紋、加入金鑰前先備份現有檔案、對放在不會被讀取的使用者檔案裡的金鑰發出警告並可以把它們複製過去（原檔不會被刪除）、檢查檔案 ACL，並執行 `sshd -t` 檢查。已經存在的金鑰不會重複加入；
   - 印出要在 Muse 中填寫的摘要：Host（這台電腦的 Tailscale IPv4）、Port 22、Username（只填 Windows 帳戶名稱，絕對不要把公開金鑰貼到 Username），以及金鑰指紋。`powershell -ExecutionPolicy Bypass -File helpers\setup-ssh.ps1 -Diagnose -NoPrompt` 會產生一份唯讀報告，內容是同樣的金鑰檔規則和最近的 OpenSSH 記錄事件。

   重複執行也是安全的。若只想預覽、不做任何變更：`powershell -ExecutionPolicy Bypass -File helpers\setup-ssh.ps1 -DryRun`（不需要系統管理員權限）。

下面各節是同樣步驟的手動做法。如果你偏好手動、Setup 視窗在你的電腦上有做不到的地方，或想了解腳本做了什麼，可以參考這些步驟。

Since 2.6.0, DeskBridge walks you through steps 1–3 itself. The **Setup** window opens the first time you start the app. Open it again any time from the tray icon → **Setup…**, or from **Bridge status** → **Setup… (Tailscale, SSH)**.

It shows four checks, each **OK** or **MISSING**:

- Tailscale is installed
- Tailscale is connected (this PC has a `100.x.x.x` address)
- DeskBridge is listening
- OpenSSH Server (sshd) is running

Then:

1. **Get Tailscale…** opens the download page if Tailscale is missing. Install it, sign in, and press **Re-check**.
2. Ask your Muse to join your tailnet (Step 2 below). That part stays manual.
3. **Set up Muse connection…** asks Windows for administrator permission once (UAC) and runs [`helpers/setup-ssh.ps1`](helpers/setup-ssh.ps1). In the window that opens, paste the **public** SSH key your Muse gave you (one line). The script:
   - installs OpenSSH Server if it is missing (it checks for `sshd.exe` and the `sshd` service first; if Windows Update / Features on Demand cannot install it, the script tells you and suggests `winget install Microsoft.OpenSSH.Preview` or Optional features), sets it to start automatically, and starts it only when it is not already running;
   - creates or updates in place the firewall rule `DeskBridge sshd (Tailscale only)`: TCP 22 from `100.64.0.0/10` only, and verifies it before disabling the default `OpenSSH-Server-In-TCP` rule if that rule allows any address. Other rules that open TCP 22 are listed and warned about, not disabled automatically;
   - accepts the Muse public key from the prompt, from `-PublicKey`, from `-PublicKeyFile`, or from the clipboard when you run it interactively. It writes to the file sshd will actually read (parsed from `sshd_config`, including `Match Group administrators`, which is usually `C:\ProgramData\ssh\administrators_authorized_keys` for an administrator). It rejects private keys, shows only the fingerprint, backs up the existing file before adding a key, warns about keys sitting in the unused user file and can copy them (the original is not deleted), checks the file ACL, and checks `sshd -t`. A key already present is not added twice;
   - prints a summary of what to enter in Muse: Host (this PC's Tailscale IPv4), Port 22, Username (the Windows account name only — never paste a public key into Username), and the key fingerprint. `powershell -ExecutionPolicy Bypass -File helpers\setup-ssh.ps1 -Diagnose -NoPrompt` is a read-only report of the same key-file rules and recent OpenSSH log events.

   It is safe to run again. To preview without changing anything: `powershell -ExecutionPolicy Bypass -File helpers\setup-ssh.ps1 -DryRun` (works without administrator rights).

The sections below are the same steps done by hand. Use them if you prefer to, if the Setup window cannot do something on your PC, or to understand what the script does.

<a id="start-with-windows-optional"></a>

### 隨 Windows 啟動（選用） / Start with Windows (optional)

在 **Bridge status** 中勾選 **Start DeskBridge when I sign in to Windows**。它會在 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 底下新增一個值 `DeskBridge`（不需要系統管理員權限），用來啟動 `DeskBridge.exe --minimized`：bridge 在系統匣執行，不會開啟視窗。想聊天時，在系統匣選單選 **Open DeskBridge window**。取消勾選就會移除這個值。預設為關閉；它指向 DeskBridge 目前執行的資料夾，所以搬移 app 之後請重新勾選。

In **Bridge status**, tick **Start DeskBridge when I sign in to Windows**. It adds one value, `DeskBridge`, under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (no administrator rights) that starts `DeskBridge.exe --minimized`: the bridge runs from the tray and no window opens. Choose **Open DeskBridge window** in the tray menu when you want the chat. Untick the box to remove the value. It is off by default, and it points at the folder DeskBridge runs from, so tick it again after moving the app.

<a id="step-1--install-tailscale-on-the-pc"></a>

## 步驟 1：在電腦上安裝 Tailscale / Step 1 — Install Tailscale on the PC

- 從 https://tailscale.com/download/windows 下載（如果有 ARM64 版就選它；一般版也可以用）。
- 安裝、登入，並讓它保持執行（時鐘旁邊的圖示）。

- Download from https://tailscale.com/download/windows (pick the ARM64 build if offered; the regular build also works).
- Install, sign in, and leave it running (icon by the clock).

<a id="step-2--connect-your-muses-machine-to-your-tailnet"></a>

## 步驟 2：把你的 Muse 所在的機器連上你的 tailnet / Step 2 — Connect your Muse's machine to your tailnet

Muse 的工作區需要加入同一個 tailnet。做法取決於你的 Muse 設定：請你的 Muse 加入，然後在 Tailscale 管理主控台（或透過它傳給你的核准連結）核准它的裝置。點一下就好。

接著確認這台電腦連得到：開啟 **Bridge status**（系統匣圖示 → **Bridge status…**）。它會列出 bridge 的位址，你要看到一個 `100.x.x.x` 的 Tailscale 位址，而不是只有 `127.0.0.1`。如果只顯示 `127.0.0.1`，表示 Tailscale 還沒連上；請回頭檢查步驟 1。

bridge 只監聽 `127.0.0.1` 和那裡顯示的 Tailscale 位址（會拒絕其他來源），所以從你的區域網路或 Wi-Fi 都連不到它。如果 Tailscale 晚一點才連上，新位址大約會在 30 秒內被套用。

Muse's workspace needs to join the same tailnet. How that works depends on your Muse setup — ask your Muse to join and approve its device in the Tailscale admin console (or via the approval link it sends you). One click.

Then confirm the PC is reachable: open **Bridge status** (tray icon → **Bridge status…**). It lists the bridge addresses — you want to see a `100.x.x.x` Tailscale address, not only `127.0.0.1`. If only `127.0.0.1` shows, Tailscale isn't connected yet; recheck Step 1.

The bridge listens only on `127.0.0.1` and the Tailscale addresses shown there (it refuses other peers), so it is not reachable from your LAN or Wi-Fi. If Tailscale connects later, the new address is picked up within about 30 seconds.

<a id="step-3--hand-over-the-token-the-safe-way-ssh-on-localhost"></a>

## 步驟 3：用安全的方式交付 token（在 localhost 上透過 SSH） / Step 3 — Hand over the token, the safe way (SSH on localhost)

*捷徑：Setup 視窗的 **Set up Muse connection…** 按鈕會幫你完成 3a–3c（見上方）。以下是手動步驟。*

- token 存放在 `%LocalAppData%\DeskBridge\bridge-token.txt`（只有你的 Windows 使用者能讀取）。Bridge status 只顯示指紋；它的 **Copy token** 按鈕會複製 token，並在 60 秒後清除剪貼簿。token 可以解鎖 bridge，所以**絕對不要貼到一般聊天、螢幕截圖或公開筆記中**。
- 穩定可行的做法：讓你的 Muse **透過同一個 tailnet 用 SSH** 連到這台電腦，*在這台電腦上*從檔案讀取 token，再呼叫 `http://127.0.0.1:8765` 上的 bridge。token 完全不會在網路上傳送。
- 為什麼不直接傳送 token、透過 tailnet 直接呼叫 bridge？這樣也可能可行，但有些安全憑證代理在透過通道轉送的請求上，無法替換已儲存的 bearer token。這時即使你儲存的 token 是正確的，bridge 也會在記錄中回報 `surrogate_received` 驗證失敗。如果你在 `bridge-log.jsonl` 中一再看到這個原因的 `auth-fail` 項目，請改用 SSH 方式，而不是重新傳送 token。

*Shortcut: the Setup window's **Set up Muse connection…** button does 3a–3c for you (see above). The manual steps follow.*

- The token is in `%LocalAppData%\DeskBridge\bridge-token.txt` (readable only by your Windows user). Bridge status shows just a fingerprint; its **Copy token** button copies the token and clears the clipboard after 60 s. It unlocks the bridge, so **never paste it into plain chat, a screenshot, or a public note**.
- The pattern that works reliably: have your Muse connect to the PC over **SSH through the same tailnet**, read the token from that file *on the PC itself*, and call the bridge at `http://127.0.0.1:8765`. The token never travels.
- Why not just send the token and call the bridge over the tailnet directly? That can work, but some secure-credential proxies fail to substitute stored bearer tokens on tunneled requests — the bridge then reports a `surrogate_received` auth failure in its log even though the token you stored was right. If you hit repeated `auth-fail` entries in `bridge-log.jsonl` with that reason, switch to the SSH route rather than re-sending the token.

<a id="3a-install-and-start-openssh-server"></a>

### 3a. 安裝並啟動 OpenSSH Server / 3a. Install and start OpenSSH Server

在**提升權限**的 PowerShell（以系統管理員身分執行）中：

```powershell
Get-WindowsCapability -Online | Where-Object Name -like 'OpenSSH*'

# Install the server if State is NotPresent. The name is usually:
Add-WindowsCapability -Online -Name OpenSSH.Server~~~~0.0.1.0

Start-Service sshd
Set-Service -Name sshd -StartupType Automatic
Get-Service sshd
```

金鑰設定好之後，確認你可以 SSH 連到自己：`ssh <YourWindowsUser>@127.0.0.1`。

In an **elevated** PowerShell (Run as administrator):

```powershell
Get-WindowsCapability -Online | Where-Object Name -like 'OpenSSH*'

# Install the server if State is NotPresent. The name is usually:
Add-WindowsCapability -Online -Name OpenSSH.Server~~~~0.0.1.0

Start-Service sshd
Set-Service -Name sshd -StartupType Automatic
Get-Service sshd
```

Confirm you can SSH to yourself once the key is in place: `ssh <YourWindowsUser>@127.0.0.1`.

<a id="3b-install-your-muses-public-key-authorized_keys"></a>

### 3b. 安裝你的 Muse 的公開金鑰（`authorized_keys`） / 3b. Install your Muse's public key (`authorized_keys`)

請你的 Muse 產生一組 SSH 金鑰，並**只傳公開金鑰**給你（一行，通常以 `ssh-ed25519` 或 `ssh-rsa` 開頭）。

**如果這個 Windows 帳戶是標準（非系統管理員）使用者**，把金鑰放在這裡：

```powershell
# Still as that user:
New-Item -ItemType Directory -Force -Path "$env:USERPROFILE\.ssh" | Out-Null
# Paste the single public-key line into this file (one key per line):
notepad "$env:USERPROFILE\.ssh\authorized_keys"
```

**如果這個 Windows 帳戶屬於 Administrators 群組**，`sshd` *不會*讀取 `%USERPROFILE%\.ssh\authorized_keys`。預設的 `sshd_config` 有一個 `Match Group administrators` 區塊，改為指向 `C:\ProgramData\ssh\administrators_authorized_keys`。這是常見的陷阱：`.ssh` 裡的金鑰看起來正確，登入卻仍然失敗。

```powershell
# Elevated PowerShell:
$keyFile = 'C:\ProgramData\ssh\administrators_authorized_keys'
# Create the file and paste the public-key line into it:
if (-not (Test-Path $keyFile)) { New-Item -ItemType File -Path $keyFile | Out-Null }
notepad $keyFile

# sshd ignores this file unless its ACL is SYSTEM + Administrators only
# (no inherited Users). Reset inheritance and grant those two:
icacls $keyFile /inheritance:r
icacls $keyFile /grant "SYSTEM:(F)" "BUILTIN\Administrators:(F)"
icacls $keyFile
```

檢查目前帳戶是否為系統管理員：

```powershell
([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
```

變更金鑰或 ACL 之後，請重新啟動服務：`Restart-Service sshd`。

Have your Muse generate an SSH key pair and send you **only the public key** (one line, usually starting with `ssh-ed25519` or `ssh-rsa`).

**If this Windows account is a standard (non-admin) user**, put the key here:

```powershell
# Still as that user:
New-Item -ItemType Directory -Force -Path "$env:USERPROFILE\.ssh" | Out-Null
# Paste the single public-key line into this file (one key per line):
notepad "$env:USERPROFILE\.ssh\authorized_keys"
```

**If this Windows account is in the Administrators group**, `sshd` does *not* read `%USERPROFILE%\.ssh\authorized_keys`. The default `sshd_config` has a `Match Group administrators` block that points at `C:\ProgramData\ssh\administrators_authorized_keys` instead. This is a common gotcha: the key looks correct in `.ssh` and login still fails.

```powershell
# Elevated PowerShell:
$keyFile = 'C:\ProgramData\ssh\administrators_authorized_keys'
# Create the file and paste the public-key line into it:
if (-not (Test-Path $keyFile)) { New-Item -ItemType File -Path $keyFile | Out-Null }
notepad $keyFile

# sshd ignores this file unless its ACL is SYSTEM + Administrators only
# (no inherited Users). Reset inheritance and grant those two:
icacls $keyFile /inheritance:r
icacls $keyFile /grant "SYSTEM:(F)" "BUILTIN\Administrators:(F)"
icacls $keyFile
```

To check whether the current account is an administrator:

```powershell
([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
```

Restart the service after changing keys or ACLs: `Restart-Service sshd`.

<a id="3c-restrict-sshds-firewall-rule-to-tailscale"></a>

### 3c. 把 sshd 的防火牆規則限制在 Tailscale / 3c. Restrict sshd's firewall rule to Tailscale

安裝 OpenSSH Server 通常會新增一條輸入規則，允許來自*任何*位址的 TCP 連接埠 22。請把它限制在 tailnet：

```powershell
# Elevated PowerShell. See what is already there:
Get-NetFirewallRule -DisplayName '*OpenSSH*' |
    Format-Table Name, DisplayName, Enabled, Direction, Action

# Disable the default any-source rule(s). The well-known name is
# OpenSSH-Server-In-TCP; list first and disable what you actually have:
Get-NetFirewallRule -DisplayName '*OpenSSH*' | Disable-NetFirewallRule

New-NetFirewallRule -DisplayName "OpenSSH (Tailscale only)" `
    -Direction Inbound -Action Allow -Protocol TCP -LocalPort 22 `
    -RemoteAddress 100.64.0.0/10
```

SSH 服務本身維持預設的綁定方式即可；擋住 tailnet 以外用戶端的是防火牆。

Installing OpenSSH Server typically adds an inbound rule that allows TCP port 22 from *any* address. Limit it to the tailnet:

```powershell
# Elevated PowerShell. See what is already there:
Get-NetFirewallRule -DisplayName '*OpenSSH*' |
    Format-Table Name, DisplayName, Enabled, Direction, Action

# Disable the default any-source rule(s). The well-known name is
# OpenSSH-Server-In-TCP; list first and disable what you actually have:
Get-NetFirewallRule -DisplayName '*OpenSSH*' | Disable-NetFirewallRule

New-NetFirewallRule -DisplayName "OpenSSH (Tailscale only)" `
    -Direction Inbound -Action Allow -Protocol TCP -LocalPort 22 `
    -RemoteAddress 100.64.0.0/10
```

Leave the SSH service itself bound as default; the firewall is what stops non-tailnet clients.

<a id="3d-port-8765-optional-extra-firewall-rule"></a>

### 3d. 連接埠 8765（選用的額外防火牆規則） / 3d. Port 8765 (optional extra firewall rule)

從 2.5.0 起，bridge 只綁定 `127.0.0.1` 和 Tailscale 位址，並丟棄其他來源，所以不需要任何規則來擋住你的區域網路。如果你想要多一層防護，或你曾經執行過 2.5.0 之前的版本（那些版本在結束之前會監聽**所有網路介面**），請新增一條只允許 tailnet 的規則，並停用先前任何「允許這個 app 在私人網路上通訊」的規則：

```powershell
# Elevated PowerShell
New-NetFirewallRule -DisplayName "DeskBridge 8765 (Tailscale only)" `
    -Direction Inbound -Action Allow -Protocol TCP -LocalPort 8765 `
    -RemoteAddress 100.64.0.0/10

# If you already clicked Allow on a Windows Firewall prompt, that rule may
# permit DeskBridge.exe or the older Muse.exe from any private-network address.
# Find it:
Get-NetFirewallRule -Direction Inbound |
    Where-Object { $_.Enabled -eq $true } |
    ForEach-Object {
        $app = ($_ | Get-NetFirewallApplicationFilter).Program
        if ($app -match 'DeskBridge\.exe$|\\Muse\.exe$') {
            [pscustomobject]@{ Name = $_.Name; DisplayName = $_.DisplayName; Program = $app }
        }
    }
# Then, if you want that broader rule off:
# Disable-NetFirewallRule -Name '<Name from above>'
```

啟動新版之前，請先結束任何舊的（2.5.0 之前的）DeskBridge 或 Muse Desktop，並用 `Get-NetTCPConnection -LocalPort 8765 -State Listen` 確認沒有殘留 `0.0.0.0` 的監聽。

Since 2.5.0 the bridge binds only to `127.0.0.1` and Tailscale addresses and drops other peers, so no rule is needed to keep your LAN out. If you want defence in depth, or you ever ran a build older than 2.5.0 (those listened on **all interfaces** until quit), add an allow rule for the tailnet only and disable any earlier "allow this app on private networks" rule:

```powershell
# Elevated PowerShell
New-NetFirewallRule -DisplayName "DeskBridge 8765 (Tailscale only)" `
    -Direction Inbound -Action Allow -Protocol TCP -LocalPort 8765 `
    -RemoteAddress 100.64.0.0/10

# If you already clicked Allow on a Windows Firewall prompt, that rule may
# permit DeskBridge.exe or the older Muse.exe from any private-network address.
# Find it:
Get-NetFirewallRule -Direction Inbound |
    Where-Object { $_.Enabled -eq $true } |
    ForEach-Object {
        $app = ($_ | Get-NetFirewallApplicationFilter).Program
        if ($app -match 'DeskBridge\.exe$|\\Muse\.exe$') {
            [pscustomobject]@{ Name = $_.Name; DisplayName = $_.DisplayName; Program = $app }
        }
    }
# Then, if you want that broader rule off:
# Disable-NetFirewallRule -Name '<Name from above>'
```

Quit any old (pre-2.5.0) DeskBridge or Muse Desktop before starting the new one, and confirm with `Get-NetTCPConnection -LocalPort 8765 -State Listen` that no `0.0.0.0` listener remains.

<a id="step-4--davinci-resolve-optional"></a>

## 步驟 4：DaVinci Resolve（選用） / Step 4 — DaVinci Resolve (optional)

首先，有一件事決定要走哪條路：你的 Resolve 版本別與版本號（Resolve → Help → About）。

- **Studio：** Preferences → System → General → *External scripting using* = **Local**，然後重新啟動 Resolve。從 python.org 安裝 Python 3.10–3.12（不要用 Microsoft Store 的替代程式）。接著 bridge 隨附的 `helpers/resolve_helper.py` 就能即時操控 Resolve：專案、匯入媒體、素材夾（bin）、用片段建立時間軸、標記、套用 LUT/CDL、算繪佇列。
- **Free（免費版）：** 外部腳本被封鎖（從 19.1 起），所以請走 app 內的方式：把本 repo `lua/` 資料夾裡的腳本複製到
  `%APPDATA%\Blackmagic Design\DaVinci Resolve\Support\Fusion\Scripts\Utility`
  它們就會出現在 Resolve 裡的 **Workspace → Scripts** 底下。檔名仍沿用上游的 `Muse - …`，所以你之前已經安裝的副本可以繼續使用。每次工作時，你的 Muse 會修改每個腳本開頭的清單／路徑。請見 [lua/README.md](lua/README.md)。

Resolve 的腳本 API 有一些在所有版本都適用的限制，統一記載在 [BRIDGE.md — Known limits](BRIDGE.md#known-limits)。

First, one fact decides the route: your Resolve edition + version (Resolve → Help → About).

- **Studio:** Preferences → System → General → *External scripting using* = **Local**, then restart Resolve. Install Python 3.10–3.12 from python.org (not the Microsoft Store stub). The bridge's bundled `helpers/resolve_helper.py` then drives Resolve live: projects, media import, bins, timelines from clips, markers, LUT/CDL apply, render queue.
- **Free:** external scripting is blocked (since 19.1), so use the in-app route: copy the scripts from this repo's `lua/` folder into
  `%APPDATA%\Blackmagic Design\DaVinci Resolve\Support\Fusion\Scripts\Utility`
  and they appear under **Workspace → Scripts** inside Resolve. They still use the upstream `Muse - …` file names so a copy you already installed keeps working. Your Muse edits the list/path at the top of each script for each job. See [lua/README.md](lua/README.md).

Resolve's scripting API has limits that apply on every edition. Those are documented once in [BRIDGE.md — Known limits](BRIDGE.md#known-limits).

<a id="safety-controls-you-keep"></a>

## 你保有的安全控制 / Safety controls you keep

- **暫停或結束：** 系統匣圖示 → *Pause bridge*，或系統匣圖示 → *Quit DeskBridge*。按視窗的 X 只會把它縮到系統匣；在你結束程式之前，bridge 會持續運作。
- **稽核記錄：** 每個呼叫都會附加到 `%LocalAppData%\DeskBridge\bridge-log.jsonl`（包含呼叫端位址和呼叫摘要；達 10 MB 時輪替，保留 5 份封存）。
- **重設 token：** 關閉 app，刪除該資料夾裡的 `bridge-token.txt`，再重新開啟，就會產生新的 token（你的 Muse 需要拿到新的 token）。
- **破壞性呼叫**（永久刪除、強制結束程序）必須明確帶上 `"confirm": true`；如果沒有，bridge 會回傳 **HTTP 400**（不是另外的狀態碼）。一般的檔案刪除會移到資源回收筒。

- **Pause or quit:** tray icon → *Pause bridge*, or tray icon → *Quit DeskBridge*. Pressing the window's X hides it to the tray; the bridge keeps running until you quit.
- **Audit log:** every call is appended to `%LocalAppData%\DeskBridge\bridge-log.jsonl` (with the caller's address and a summary of the call; rotated at 10 MB, 5 archives kept).
- **Token reset:** close the app, delete `bridge-token.txt` in that folder, reopen — a fresh token is generated (your Muse will need the new one).
- **Destructive calls** (permanent delete, kill process) require an explicit `"confirm": true`; if it is missing, the bridge returns **HTTP 400** (not a separate status). Normal file removal goes to the Recycle Bin.

<a id="data-folder"></a>

## 資料夾 / Data folder

DeskBridge 把 token、稽核記錄、視窗位置、設定（`settings.json`：是否已顯示過 Setup 視窗）和 WebView2 設定檔存放在：

```
%LocalAppData%\DeskBridge
```

較舊的非官方版本使用 `%LocalAppData%\MuseDesktop`。第一次啟動時，如果 `DeskBridge` 不存在而 `MuseDesktop` 存在，app 會把舊資料夾複製一次（不會搬移或刪除它）。複製時會略過符號連結和 junction。如果複製失敗，DeskBridge 會用全新的資料夾啟動，你需要重新登入並交付新的 token。

設定 `DESKBRIDGE_DATA_DIR` 可以改用其他資料夾（此時會略過移轉），設定 `DESKBRIDGE_PORT`（1024–65535）可以改用其他連接埠監聽，例如在正式版旁邊執行一份測試用副本。

DeskBridge stores the token, audit log, window position, settings (`settings.json`: whether the Setup window has been shown), and WebView2 profiles in:

```
%LocalAppData%\DeskBridge
```

Older unofficial builds used `%LocalAppData%\MuseDesktop`. On first launch, if `DeskBridge` does not exist and `MuseDesktop` does, the app copies the old folder once (it does not move or delete it). The copy skips symlinks and junctions. If the copy fails, DeskBridge starts with a fresh folder and you will need to sign in again and hand over a new token.

Set `DESKBRIDGE_DATA_DIR` to use a different folder (the migration is then skipped), and `DESKBRIDGE_PORT` (1024–65535) to listen on another port, for example to run a test copy beside the real one.

<a id="build-from-source"></a>

## 從原始碼建置 / Build from source

需要 .NET 8 SDK。專案檔是 `DeskBridge.csproj`。它沒有寫死 RuntimeIdentifier；請用 `-r` 選擇目標平台（self-contained 發佈時必須指定）。

```powershell
git clone https://github.com/JackalZheng/deskbridge-windows.git
cd deskbridge-windows
# x64 (Intel/AMD):
dotnet publish DeskBridge.csproj -c Release -r win-x64 --self-contained
# ARM64 (Snapdragon):
dotnet publish DeskBridge.csproj -c Release -r win-arm64 --self-contained
```

不加 `-r` 直接執行 `dotnet build DeskBridge.csproj`，會以你建置所在的機器為目標（在 x64 電腦上就是 win-x64）。需要特定 RID 時，以及發佈時，請一律加上 `-r`。

輸出會放在 `bin\Release\net8.0-windows\<rid>\publish\`。這個專案是單一的 .NET 8 WinForms app（`Program.cs`、`MainForm.cs`、`SetupForm.cs`、`SetupChecks.cs`、`AppSettings.cs`、`AutoStart.cs`、`BridgeServer.cs`、`BridgeApps.cs`、`GxButton.cs`、`WebGuard.cs`，加上 `helpers/`），除了 WebView2 之外沒有任何第三方相依套件。

C# 命名空間仍是 `MuseDesktop`（`RootNamespace` 也沒變），這樣這次改名就不需要大範圍、未經測試的重構。執行檔名稱是 `DeskBridge.exe`。

Requires the .NET 8 SDK. The project file is `DeskBridge.csproj`. It does not hardcode a RuntimeIdentifier; pass `-r` to choose the target (this is required for a self-contained publish).

```powershell
git clone https://github.com/JackalZheng/deskbridge-windows.git
cd deskbridge-windows
# x64 (Intel/AMD):
dotnet publish DeskBridge.csproj -c Release -r win-x64 --self-contained
# ARM64 (Snapdragon):
dotnet publish DeskBridge.csproj -c Release -r win-arm64 --self-contained
```

A plain `dotnet build DeskBridge.csproj` without `-r` targets the machine you are building on (on an x64 PC, that is win-x64). Always pass `-r` when you want a specific RID, and when you publish.

Output lands in `bin\Release\net8.0-windows\<rid>\publish\`. The project is a single .NET 8 WinForms app (`Program.cs`, `MainForm.cs`, `SetupForm.cs`, `SetupChecks.cs`, `AppSettings.cs`, `AutoStart.cs`, `BridgeServer.cs`, `BridgeApps.cs`, `GxButton.cs`, `WebGuard.cs`; plus `helpers/`) with no third-party dependencies beyond WebView2.

The C# namespace is still `MuseDesktop` (and `RootNamespace` is unchanged) so this rename would not require a wide, untested refactor. The executable name is `DeskBridge.exe`.

<a id="troubleshooting"></a>

## 疑難排解 / Troubleshooting

- **視窗一片空白：** 檢查網路連線，關閉後重新開啟 app。
- **連不到 bridge：** Bridge status 應該顯示 *running*；確認這台電腦上的 Tailscale 已連線，而且有列出 Tailscale 位址。只有 `127.0.0.1` 和 Tailscale 位址可以連線；來自區域網路的請求會依設計被丟棄。
- **記錄中出現驗證失敗：** 請見步驟 3，改用 SSH 方式；不要一直重新傳送 token。記錄中記下的原因（絕不包含 token 本身）有 `no_token`、`surrogate_received` 和 `token_mismatch`。
- **Setup 視窗顯示紅色項目：** 項目下方那一行會說明缺少什麼。修正後按 **Re-check**（視窗也會每隔幾秒自動更新）。這台電腦取得 `100.x.x.x` 位址後，*Tailscale is connected* 就會變成綠色。
- **按了「Set up Muse connection」沒反應：** Windows 權限提示可能被拒絕了，或被其他視窗擋住。再按一次按鈕，或手動執行這些步驟（步驟 3）。
- **想再開啟 Setup 視窗：** 系統匣圖示 → **Setup…**。
- **SSH 連得上，但系統管理員帳戶的金鑰被忽略：** 你可能改的是 `%USERPROFILE%\.ssh\authorized_keys`，而不是 `administrators_authorized_keys`，或那個檔案的 ACL 不正確。請重新檢查步驟 3b。

- **Blank window:** check your internet connection, close and reopen the app.
- **Bridge not reachable:** Bridge status should say *running*; check Tailscale is connected on the PC, and that the Tailscale address is listed. Only `127.0.0.1` and Tailscale addresses can connect; a request from your LAN is dropped by design.
- **Auth failures in the log:** see Step 3 — use the SSH route; don't keep re-sending the token. Reasons recorded in the log (never the token itself) are `no_token`, `surrogate_received`, and `token_mismatch`.
- **Setup window shows a red item:** the line under it says what is missing. Fix it, then press **Re-check** (the window also refreshes every few seconds). *Tailscale is connected* turns green once this PC has a `100.x.x.x` address.
- **"Set up Muse connection" did nothing:** the Windows permission prompt was probably declined or hidden behind another window. Click the button again, or run the steps by hand (Step 3).
- **Setup window should open again:** tray icon → **Setup…**.
- **SSH succeeds but key is ignored for an admin account:** you likely edited `%USERPROFILE%\.ssh\authorized_keys` instead of `administrators_authorized_keys`, or the ACL on that file is wrong. Recheck Step 3b.
