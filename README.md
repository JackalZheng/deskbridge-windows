# DeskBridge for Windows

> **語言 / Language：** 本文件為繁體中文與英文對照，每一節先列繁體中文，再列英文。
>
> This document is bilingual: each section is in Traditional Chinese first, then English.

非官方的 [Muse](https://muse.ai)（Meta 的個人 AI 代理）Windows 桌面 app，並附帶一個本機 **bridge**，讓你的 Muse 透過只有你能控制的私人網路操作你自己的電腦：管理檔案、執行程式和腳本，以及操控 DaVinci Resolve。

Meta 現在有官方的 Windows app，聊天體驗（Quick chat、全域聽寫）和逐項核准的 GUI 操作請用官方版；但官方版不能執行 shell、腳本或終端指令。DeskBridge 補的是這一塊：讓 Muse 能跑腳本、批次處理檔案、在你不在場時無人值守地完成深度工作。兩者可以並存，互不取代。

> **可搭配 Muse（Meta）使用，與 Meta 無關。** 這是社群專案。它也*不是*給 Muse Code（Meta 另一個在終端機執行的程式開發代理）用的，而是給個人版 Muse 代理使用。

An unofficial desktop app for [Muse](https://muse.ai) (Meta's personal AI agent) on Windows, plus a local **bridge** that lets your Muse work on your own PC — manage files, run programs and scripts, and drive DaVinci Resolve — over a private network that only you control.

Meta now ships an official Windows app — use it for the chat experience (Quick chat, global dictation) and approval-gated GUI control. What the official app cannot do is run a shell, scripts, or terminal commands. That is the gap DeskBridge fills: script execution, batch file work, and unattended deep control while you are away from the keyboard. The two apps coexist; neither replaces the other.

> **Works with Muse (Meta). Not affiliated with Meta.** This is a community project. It is also *not* for Muse Code (Meta's separate terminal coding agent) — this is for the personal Muse agent.

![DeskBridge main window: Muse running inside DeskBridge on Windows](docs/screenshot-main.png)

還沒有 Muse 帳號？可用邀請碼 `9GECKC`。 
    New to Muse? Invite code: `9GECKC`.

## 與官方 app 的分工 / How this differs from the official app

| | 官方 Muse Windows app | DeskBridge |
|---|---|---|
| 聊天介面 | Quick chat、全域聽寫、系統匣常駐 | muse.ai 網頁外殼 |
| 操作電腦 | GUI 點按，逐項核准 | `/exec/*` 完整遠端執行（腳本、程式、批次檔案） |
| 無人值守 | 否，操作時你在場核准 | 是，token 授權後可背景執行 |
| 安全模型 | 細粒度權限、逐項核准卡 | 全有全無的 token，靠網路層（loopback + Tailscale）與稽核記錄 |
| 簽章／安裝 | Microsoft Store，有簽章 | zip 解壓，無簽章，首次執行過 SmartScreen |

## 致謝與來源 / Credits / origin

DeskBridge 是 [Tré Shepard](https://www.youtube.com/@ShepardBrosFilms)（Shepard Bros Films）所開發的 [Muse Desktop for Windows](https://github.com/treshepard/muse-desktop-windows) 改名後、獨立維護的 fork。上游專案採用 MIT 授權。Tré 的原始作品，包括本專案起始的 v2.3.1 版，是這個專案的基礎；兩份著作權聲明請見 [LICENSE](LICENSE)。

原始專案由 Tré Shepard 運用 Muse（Meta 的個人 AI 代理）開發，並由 Tré 負責指導、測試和審查。

DeskBridge is a renamed, independently maintained fork of [Muse Desktop for Windows](https://github.com/treshepard/muse-desktop-windows) by [Tré Shepard](https://www.youtube.com/@ShepardBrosFilms) (Shepard Bros Films). The upstream project is MIT-licensed. Tré's original work, including the v2.3.1 release this tree starts from, is the foundation; see [LICENSE](LICENSE) for both copyright notices.

The original project was created by Tré Shepard utilizing Muse, Meta's personal AI agent, under Tré's direction, testing, and review.

## 下載 / Download

預先建置好的 **DeskBridge** 版本放在本 repo 的 [Releases](https://github.com/JackalZheng/deskbridge-windows/releases) 頁面（每種架構各一個 zip，沒有安裝程式）。目前的版本是 [v2.6.0](https://github.com/JackalZheng/deskbridge-windows/releases/tag/v2.6.0)。

你也可以：

- 從原始碼建置（請見 [SETUP.md](SETUP.md#build-from-source)）。專案沒有寫死 RID；發佈時請加上 `-r win-x64` 或 `-r win-arm64`。
- 使用上游最後一個預先建置版本 [v2.3.1 of Muse Desktop for Windows](https://github.com/treshepard/muse-desktop-windows/releases/tag/v2.3.1)。那個 zip **只支援 Windows on ARM64**（`Muse.exe`），而且用的是上游的產品名稱，不是 DeskBridge。

預先建置的執行檔沒有程式碼簽章。下載 zip 或自行建置 exe 之後，請自己計算 SHA-256，並和該版本一併公布的雜湊值比對：

```powershell
Get-FileHash .\DeskBridge.exe -Algorithm SHA256
# or:
certutil -hashfile .\DeskBridge.exe SHA256
```

執行你信任的版本：

1. 解壓縮到任何位置（例如「文件」裡的 `DeskBridge` 資料夾）。資料夾內容請保持完整，`DeskBridge.exe` 旁邊需要有它的 DLL 和 `helpers` 資料夾。
2. 按兩下 `DeskBridge.exe`，用你的 Muse 帳號登入。登入狀態會被記住。
3. 第一次執行時，會出現兩個 Windows 提示：
   - **SmartScreen**（「Windows 已保護您的電腦」/ "Windows protected your PC"）：因為 app 沒有簽章，請點 **其他資訊 → 仍要執行**（**More info → Run anyway**）。
   - **防火牆**：可以直接按 **取消**（**Cancel**）。bridge 只監聽 `127.0.0.1` 和你的 Tailscale 位址，所以不需要為公用或私人網路開任何輸入防火牆規則。請見下方的安全說明和 [SECURITY.md](SECURITY.md)。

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

## 安全性：啟用 bridge 前請先閱讀 / Security — read this before enabling the bridge

bridge 刻意讓你的 Muse 對執行它的電腦擁有廣泛的控制權：檔案、程式和 app 自動化。這正是這個專案的目的，也代表安全模型非常重要。

- **誰可以連線。** bridge 只綁定 `127.0.0.1` 和這台電腦自己的 Tailscale 位址（`100.64.0.0/10`），並拒絕其他任何來源，所以你的區域網路和 Wi-Fi 都連不到它。網頁也無法呼叫它（帶有 `Origin` 標頭或外部 `Host` 的請求都會被拒絕）。絕對不要對 8765 做連接埠轉送，也不要把它暴露到網際網路上。詳細內容和剩餘風險請見 [SECURITY.md](SECURITY.md)。
- **token 就是鑰匙。** 請把 `%LocalAppData%\DeskBridge\bridge-token.txt` 當成密碼看待。Bridge status 只會顯示指紋；**Copy token** 會在 60 秒後清除剪貼簿。請透過安全的管道交給你的 Muse，絕對不要貼在一般聊天中或出現在螢幕截圖裡。呼叫端一旦取得 token，`/exec/*` 就等於可以在這台電腦上完整地遠端執行任何指令。
- **暫停是真的會停。** 只要覺得不對勁，從系統匣選 Pause bridge（或從系統匣選 Quit DeskBridge）就會立即停止所有呼叫，稽核記錄會列出所有執行過的內容。按視窗的 X 只會把 DeskBridge 縮到系統匣；在你結束程式之前，bridge 都會持續運作。
- 你要為你請代理用它做的事負責。先從唯讀的工作（整理、產生報告）開始，再嘗試具破壞性的操作。

The bridge deliberately gives your Muse broad control of the PC it runs on: files, programs, and app automation. That is the point of the project, and it means the safety model matters.

- **Who can connect.** The bridge binds only to `127.0.0.1` and the PC's own Tailscale addresses (`100.64.0.0/10`), and refuses any other peer, so your LAN and Wi-Fi cannot reach it. Browser pages cannot call it either (requests carrying an `Origin` header, or a foreign `Host`, are refused). Never port-forward 8765 or expose it to the internet. Details and residual risks are in [SECURITY.md](SECURITY.md).
- **The token is the keys.** Treat `%LocalAppData%\DeskBridge\bridge-token.txt` like a password. Bridge status shows only a fingerprint; **Copy token** clears the clipboard after 60 s. Share it with your Muse through a secure channel, never in plain chat or a screenshot. `/exec/*` is full remote execution on this PC once a caller has the token.
- **Pause is real.** If anything looks off, tray → Pause bridge (or tray → Quit DeskBridge) stops all calls immediately, and the audit log shows everything that ran. Pressing the window's X hides DeskBridge to the tray; the bridge stays on until you quit.
- You are responsible for what you ask your agent to do with it. Start with read-only tasks (organize, report) before destructive ones.

## 快速開始 / Quick start

- **只用 app：** 下載或建置、解壓縮、執行、登入。在你設定之前，bridge 都會保持閒置；它只監聽本機迴路（loopback）和 Tailscale，而且除了 `/health` 以外，每個呼叫都需要 token。
- **bridge：** 第一次啟動時會開啟 **Setup** 視窗，檢查 Tailscale、bridge 和 OpenSSH Server，並提供一個按鈕安裝 Tailscale，另一個按鈕（只會跳出一次 Windows 權限提示）為你的 Muse 設定 SSH；請見 [SETUP.md](SETUP.md)（約 10 分鐘，有你的 Muse 協助，也附手動步驟）。
- **隨 Windows 啟動（選用）：** Bridge status 裡有一個核取方塊，勾選後在你登入 Windows 時，DeskBridge 會以隱藏在系統匣的方式啟動。[BRIDGE.md](BRIDGE.md) 記載了設計、完整的端點清單、請求範例和狀態碼。
- **關閉按鈕：** 按 X（或 Alt+F4）會把視窗縮到系統匣，bridge 會繼續運作。按兩下系統匣圖示，或選 *Open DeskBridge window*，就能叫回視窗。要結束程式，請在系統匣選單選 *Quit DeskBridge*。

如果你之前用過 Muse Desktop for Windows，DeskBridge 第一次啟動時會把 `%LocalAppData%\MuseDesktop` 複製一份到 `%LocalAppData%\DeskBridge`（包含 token、記錄檔、視窗位置和 WebView2 登入狀態），只會複製這一次。舊資料夾會保留下來當作備份。詳細內容請見 [SETUP.md](SETUP.md#data-folder)。

- **Just the app:** download or build, unzip, run, sign in. The bridge stays idle until you set it up; it listens on loopback and Tailscale only, and every call except `/health` needs the token.
- **The bridge:** the **Setup** window opens on first start and checks Tailscale, the bridge and OpenSSH Server, with one button to install Tailscale and one (a single Windows permission prompt) to set up SSH for your Muse; see [SETUP.md](SETUP.md) (~10 minutes, with your Muse helping, manual steps included).
- **Start with Windows (optional):** a checkbox in Bridge status starts DeskBridge hidden in the tray when you sign in. [BRIDGE.md](BRIDGE.md) documents the design, the exact endpoint list, request examples, and status codes.
- **Close button:** pressing X (or Alt+F4) hides the window to the system tray; the bridge keeps running. Double-click the tray icon, or choose *Open DeskBridge window*, to bring it back. Choose *Quit DeskBridge* in the tray menu to exit.

If you previously ran Muse Desktop for Windows, DeskBridge copies `%LocalAppData%\MuseDesktop` to `%LocalAppData%\DeskBridge` once on first launch (token, log, window position, WebView2 sign-in). The old folder is left in place as a backup. Details are in [SETUP.md](SETUP.md#data-folder).

## 文件 / Documentation

- [SETUP.md](SETUP.md) — Setup 視窗、Tailscale、SSH 連線方式、防火牆、Resolve、從原始碼建置 / the Setup window, Tailscale, the SSH route, firewall, Resolve, building from source
- [SECURITY.md](SECURITY.md) — 威脅模型、受保護的範圍、剩餘風險、如何回報問題 / threat model, what is protected, residual risks, how to report a problem
- [BRIDGE.md](BRIDGE.md) — bridge 設計、端點、範例、狀態碼、已知限制、開發路線圖 / bridge design, endpoints, examples, status codes, known limits, roadmap
- [lua/README.md](lua/README.md) — DaVinci Resolve 免費版的 Lua 腳本 / DaVinci Resolve Free-edition Lua scripts
- [CHANGELOG.md](CHANGELOG.md) — 版本更新記錄 / changelog

## 授權 / License

MIT，請見 [LICENSE](LICENSE)。歡迎使用、fork、改進。如果你用它做出了很酷的東西，歡迎提一下 Shepard Bros Films，但不強制。

MIT — see [LICENSE](LICENSE). Use it, fork it, improve it. If you build something cool with it, a shout-out to Shepard Bros Films is appreciated but not required.
