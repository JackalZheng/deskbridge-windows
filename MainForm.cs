using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MuseDesktop;

/// <summary>
/// A single window that hosts muse.ai, the same approach as the official
/// Mac app (the web app inside a native window). Login cookies persist in
/// the user's LocalAppData so sign-in survives restarts.
/// </summary>
public sealed class MainForm : Form
{
    private const string HomeUrl = "https://muse.ai";

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };

    private readonly string _dataDir = ResolveDataDir();

    private string SettingsPath => Path.Combine(_dataDir, "window.json");

    private BridgeServer? _bridge;
    private NotifyIcon? _tray;
    private readonly AppSettings _settings;
    private bool _startHidden;
    private bool _everShown;
    private bool _requestExit;
    private System.Windows.Forms.Timer? _clipboardTimer;
    private Button _btnBack = null!;
    private Button _btnForward = null!;
    private Label _urlLabel = null!;

    public MainForm(bool startHidden = false)
    {
        _startHidden = startHidden;
        _settings = AppSettings.Load(_dataDir);
        Text = "DeskBridge";
        Width = 1240;
        Height = 820;
        MinimumSize = new Size(480, 360);
        Controls.Add(_web);

        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        BuildNavBar();
        StartBridge();
        SetupTray();

        RestoreSavedBounds();

        Load += OnLoad;
        Shown += (_, _) =>
        {
            _everShown = true;
            // First run: open the Setup window once the main window is up.
            BeginInvoke(new Action(MaybeShowFirstRunSetup));
        };
        FormClosing += OnClosing;

        if (_startHidden)
        {
            // Create the window handle now so closing from the tray works even
            // though the window is never shown (Load, and with it the WebView,
            // waits for the first time the window is opened).
            _ = Handle;
        }
    }

    // --minimized: the app starts in the tray with the bridge running and no
    // window. "Open DeskBridge window" in the tray menu shows it.
    protected override void SetVisibleCore(bool value)
    {
        base.SetVisibleCore(_startHidden ? false : value);
    }

    private void MaybeShowFirstRunSetup()
    {
        if (_settings.SetupWizardShown || IsDisposed) return;
        _settings.SetupWizardShown = true;
        _settings.Save(_dataDir);
        ShowSetup(this);
    }

    private void ShowSetup(IWin32Window? owner)
    {
        using var form = new SetupForm(_bridge);
        form.ShowDialog(owner);
    }

    private void ShowMainWindow()
    {
        _startHidden = false;
        Show();
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }
        Activate();
    }

    // ---------- Navigation (v2.3, Opera GX style) ----------
    // Following a link used to strand the user on the target page with no way
    // back to chat short of restarting the app. The GX-style sidebar +
    // Alt+Left / Alt+Right fix that.

    private void BuildNavBar()
    {
        // v2.3 — Opera GX style: the horizontal bar is gone.
        // GX's signature is a slim LEFT SIDEBAR of icon buttons on
        // near-black, neon-red accents, angular chamfered buttons
        // (GxButton), plus a dark top strip with an omnibox-style
        // address pill. Icons are Segoe MDL2 Assets glyphs, which
        // Windows renders at exact size.
        var iconFont = new Font("Segoe MDL2 Assets", 15f);
        var tips = new ToolTip();

        GxButton SideButton(string glyph, string tip, Action onClick)
        {
            var btn = new GxButton
            {
                Text = glyph,
                Size = new Size(46, 46),
                Font = iconFont,
            };
            tips.SetToolTip(btn, tip);
            btn.Click += (_, _) => onClick();
            return btn;
        }

        // --- Sidebar (docked first: full height on the left) ---
        var sidebar = new Panel
        {
            Dock = DockStyle.Left,
            Width = 60,
            BackColor = Color.FromArgb(11, 11, 18),
        };
        var accent = new Panel
        {
            Dock = DockStyle.Right,
            Width = 2,
            BackColor = GxButton.GxRed,
        };
        sidebar.Controls.Add(accent);

        var topGroup = new Panel { Dock = DockStyle.Top, Height = 238, BackColor = Color.Transparent };
        _btnBack = SideButton("\uE72B", "Back (Alt+Left)", () =>
        {
            if (_web.CanGoBack) _web.GoBack();
        });
        _btnBack.Location = new Point(6, 12);
        _btnForward = SideButton("\uE72A", "Forward (Alt+Right)", () =>
        {
            if (_web.CanGoForward) _web.GoForward();
        });
        _btnForward.Location = new Point(6, 66);
        var btnReload = SideButton("\uE72C", "Reload (F5)", () => _web.Reload());
        btnReload.Location = new Point(6, 120);
        var btnHome = SideButton("\uE80F", "Back to Muse chat (Alt+Home)", () =>
        {
            _web.Source = new Uri(HomeUrl);
        });
        btnHome.Location = new Point(6, 174);
        topGroup.Controls.Add(_btnBack);
        topGroup.Controls.Add(_btnForward);
        topGroup.Controls.Add(btnReload);
        topGroup.Controls.Add(btnHome);
        sidebar.Controls.Add(topGroup);

        var bottomGroup = new Panel { Dock = DockStyle.Bottom, Height = 62, BackColor = Color.Transparent };
        var btnBridge = SideButton("\uE713", "Bridge status", () => ShowBridgeStatus());
        btnBridge.Location = new Point(6, 6);
        bottomGroup.Controls.Add(btnBridge);
        sidebar.Controls.Add(bottomGroup);

        // --- Top strip with the address pill ---
        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Color.FromArgb(15, 15, 23),
        };
        var wordmark = new Label
        {
            Text = "DeskBridge",
            Location = new Point(14, 13),
            AutoSize = true,
            ForeColor = GxButton.GxRed,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold | FontStyle.Italic),
        };
        topBar.Controls.Add(wordmark);

        var pill = new Panel
        {
            Location = new Point(136, 8),
            Height = 30,
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
            BackColor = Color.FromArgb(26, 26, 40),
        };
        pill.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(58, 58, 84));
            e.Graphics.DrawRectangle(pen, 0, 0, pill.Width - 1, pill.Height - 1);
            using var accentBrush = new SolidBrush(GxButton.GxRed);
            e.Graphics.FillRectangle(accentBrush, 0, 0, 3, pill.Height);
        };
        _urlLabel = new Label
        {
            Location = new Point(14, 6),
            AutoSize = false,
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
            ForeColor = Color.FromArgb(198, 198, 216),
            Font = new Font("Segoe UI", 9.5f),
            Text = HomeUrl,
        };
        pill.Controls.Add(_urlLabel);
        topBar.Controls.Add(pill);
        topBar.Resize += (_, _) =>
        {
            pill.Width = Math.Max(120, topBar.Width - 136 - 14);
            if (_urlLabel is not null) _urlLabel.Width = Math.Max(80, pill.Width - 24);
        };

        // Dock order matters: add the top strip first, then the sidebar,
        // so the sidebar claims the full-height left edge (GX layout)
        // and the strip fills the top of what remains.
        Controls.Add(topBar);
        Controls.Add(sidebar);
        UpdateNavState();
    }

    private void UpdateNavState()
    {
        if (_btnBack is null) return;
        _btnBack.Enabled = _web.CanGoBack;
        _btnForward.Enabled = _web.CanGoForward;
        _btnBack.ForeColor = _btnBack.Enabled ? Color.White : Color.FromArgb(120, 118, 160);
        _btnForward.ForeColor = _btnForward.Enabled ? Color.White : Color.FromArgb(120, 118, 160);
        try { _urlLabel.Text = _web.Source?.ToString() ?? HomeUrl; } catch { }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        try
        {
            if (keyData == (Keys.Alt | Keys.Left))
            {
                if (_web.CanGoBack) _web.GoBack();
                return true;
            }
            if (keyData == (Keys.Alt | Keys.Right))
            {
                if (_web.CanGoForward) _web.GoForward();
                return true;
            }
            if (keyData == (Keys.Alt | Keys.Home))
            {
                _web.Source = new Uri(HomeUrl);
                return true;
            }
            if (keyData == Keys.F5)
            {
                _web.Reload();
                return true;
            }
        }
        catch { /* navigation shortcuts are a nicety */ }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async void OnLoad(object? sender, EventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_dataDir);
            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: Path.Combine(_dataDir, "WebView2"));
            await _web.EnsureCoreWebView2Async(env);

            var core = _web.CoreWebView2;
            WebGuard.Harden(core);

            // Links that would open a new window stay inside the app instead.
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (WebGuard.IsWebUri(args.Uri))
                {
                    core.Navigate(args.Uri);
                }
            };

            // Keep the nav bar's back/forward state and URL current.
            core.NavigationStarting += (_, _) => UpdateNavState();
            core.NavigationCompleted += (_, _) => UpdateNavState();
            core.SourceChanged += (_, _) => UpdateNavState();
            core.HistoryChanged += (_, _) => UpdateNavState();

            _web.Source = new Uri(HomeUrl);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "DeskBridge needs the Microsoft Edge WebView2 Runtime. It ships with " +
                "Windows 11, so if you see this, install it from " +
                "https://developer.microsoft.com/microsoft-edge/webview2/ " +
                "and try again.\n\nDetails: " + ex.Message,
                "DeskBridge",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    // ---------- DeskBridge (v2) ----------

    private void StartBridge()
    {
        try
        {
            Directory.CreateDirectory(_dataDir);
            _bridge = new BridgeServer(_dataDir);
            BridgeServer.UiThreadInvoke = action => BeginInvoke(action);
            _bridge.Start();
        }
        catch (Exception ex)
        {
            // The chat window matters more than the bridge; report, don't die.
            LastBridgeError = ex.Message;
        }
    }

    private string? LastBridgeError { get; set; }

    private void SetupTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open DeskBridge window", null, (_, _) => ShowMainWindow());
        menu.Items.Add("Bridge status…", null, (_, _) => ShowBridgeStatus());
        menu.Items.Add("Setup…", null, (_, _) => ShowSetup(Visible ? this : null));
        menu.Items.Add(new ToolStripSeparator());
        var pauseItem = new ToolStripMenuItem("Pause bridge");
        pauseItem.Click += (_, _) =>
        {
            if (_bridge is null) return;
            _bridge.Paused = !_bridge.Paused;
            pauseItem.Text = _bridge.Paused ? "Resume bridge" : "Pause bridge";
            UpdateTrayText();
        };
        menu.Items.Add(pauseItem);
        menu.Items.Add("Quit DeskBridge", null, (_, _) => RequestExit());

        _tray = new NotifyIcon
        {
            Icon = Icon,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowMainWindow();
        UpdateTrayText();
    }

    private void UpdateTrayText()
    {
        if (_tray is null) return;
        var state = _bridge is null ? "off"
            : _bridge.Paused ? "paused"
            : _bridge.Running ? $"on :{BridgeServer.Port}" : "error";
        _tray.Text = "DeskBridge — bridge " + state;
    }

    private void ShowBridgeStatus()
    {
        var addresses = (_bridge?.BindAddresses ?? new[] { "127.0.0.1" })
            .Select(ip => $"http://{ip}:{BridgeServer.Port}").ToList();
        if (addresses.Count == 0)
        {
            addresses.Add($"http://127.0.0.1:{BridgeServer.Port}");
        }

        var form = new Form
        {
            Text = "DeskBridge",
            Width = 560,
            Height = 600,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        var label = new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            Text =
                "Bridge: " + (_bridge?.Running == true ? "running" : "NOT running") +
                (_bridge?.Paused == true ? " (paused)" : "") + "\n" +
                (LastBridgeError is not null ? "Error: " + LastBridgeError + "\n" : "") +
                (_bridge?.LastError is not null ? "Error: " + _bridge.LastError + "\n" : "") +
                "\nListening on (give Muse the Tailscale one):\n" +
                string.Join("\n", addresses) +
                "\n\nToken: hidden. Use \"Copy token\" below; it unlocks this PC's bridge, " +
                "so keep it private. The clipboard is cleared after 60 seconds." +
                "\nToken fingerprint (safe to share): " +
                (_bridge?.ExpectedTokenFingerprint ?? "-") +
                "\n\nLast rejected call: " +
                (_bridge is null || _bridge.AuthFailureCount == 0
                    ? "none since this app started"
                    : _bridge.LastAuthFailureAt + " — reason: " + _bridge.LastAuthFailureCategory +
                      ", received fingerprint: " +
                      (string.IsNullOrEmpty(_bridge.LastAuthFailureReceivedFingerprint)
                          ? "(none)" : _bridge.LastAuthFailureReceivedFingerprint) +
                      " (" + _bridge.AuthFailureCount + " total)") +
                "\nReasons: no_token = no credential arrived; surrogate_received = " +
                "Muse's placeholder was not swapped for the real token on the way; " +
                "token_mismatch = a different token arrived." +
                "\n\nYour Muse reaches the bridge over your private Tailscale network.\n" +
                "The bridge listens only on the addresses above (loopback + Tailscale) " +
                "and refuses connections from any other address.\n" +
                "Log: " + Path.Combine(_dataDir, "bridge-log.jsonl"),
        };
        var copyToken = new Button { Text = "Copy token", Dock = DockStyle.Bottom, Height = 34 };
        copyToken.Click += (_, _) =>
        {
            if (_bridge is null) return;
            var token = _bridge.Token;
            Clipboard.SetText(token);
            // Do not leave the secret on the clipboard; clear it if it is still ours.
            _clipboardTimer?.Stop();
            _clipboardTimer?.Dispose();
            _clipboardTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
            _clipboardTimer.Tick += (_, _) =>
            {
                _clipboardTimer?.Stop();
                try
                {
                    if (Clipboard.ContainsText() && Clipboard.GetText() == token) Clipboard.Clear();
                }
                catch { /* clipboard busy; nothing more to do */ }
            };
            _clipboardTimer.Start();
        };
        var copyAddr = new Button { Text = "Copy Tailscale address", Dock = DockStyle.Bottom, Height = 34 };
        copyAddr.Click += (_, _) =>
        {
            var ts = addresses.FirstOrDefault(a => !a.Contains("127.0.0.1"));
            Clipboard.SetText(ts ?? addresses[0]);
        };
        var autoStart = new CheckBox
        {
            Text = "Start DeskBridge when I sign in to Windows (hidden in the tray)",
            Dock = DockStyle.Bottom,
            Height = 30,
            Padding = new Padding(10, 0, 0, 0),
            Checked = AutoStart.IsEnabled(),
        };
        var updatingAutoStart = false;
        autoStart.CheckedChanged += (_, _) =>
        {
            if (updatingAutoStart) return;
            try
            {
                AutoStart.Set(autoStart.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show(form, "Could not change this setting: " + ex.Message, "DeskBridge",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                updatingAutoStart = true;
                autoStart.Checked = AutoStart.IsEnabled();
                updatingAutoStart = false;
            }
        };
        var setup = new Button { Text = "Setup… (Tailscale, SSH)", Dock = DockStyle.Bottom, Height = 34 };
        setup.Click += (_, _) => ShowSetup(form);
        form.Controls.Add(label);
        form.Controls.Add(setup);
        form.Controls.Add(autoStart);
        form.Controls.Add(copyAddr);
        form.Controls.Add(copyToken);
        form.ShowDialog(Visible ? this : null);
    }

    // The window Close button and Alt+F4 hide to the tray. Only an explicit
    // quit (tray → Quit DeskBridge), Application.Exit, or Windows shutdown /
    // logoff actually exits and stops the bridge.
    internal static bool ShouldHideToTray(CloseReason reason, bool requestExit)
        => !requestExit && reason == CloseReason.UserClosing;

    private void RequestExit()
    {
        _requestExit = true;
        Close();
    }

    private void HideToTray()
    {
        Hide();
        if (_everShown) SaveWindowBounds();
        MaybeShowCloseToTrayTip();
    }

    private void MaybeShowCloseToTrayTip()
    {
        if (!_everShown || _settings.CloseToTrayTipShown || _tray is null) return;
        _settings.CloseToTrayTipShown = true;
        _settings.Save(_dataDir);
        try
        {
            _tray.BalloonTipTitle = "DeskBridge is still running";
            _tray.BalloonTipText =
                "The window was hidden to the system tray. The bridge stays on. " +
                "To quit, right-click the tray icon and choose Quit DeskBridge.";
            _tray.BalloonTipIcon = ToolTipIcon.Info;
            _tray.ShowBalloonTip(5000);
        }
        catch { /* balloon tips are optional */ }
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (ShouldHideToTray(e.CloseReason, _requestExit))
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        try
        {
            if (_tray is not null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }
            _bridge?.Dispose();
            _bridge = null;
        }
        catch { }
        SaveWindowBounds();
    }

    private void SaveWindowBounds()
    {
        // A window that was never shown (started with --minimized) has no
        // position worth saving; keep the one from the last real session.
        if (!_everShown) return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            var state = new SavedWindow
            {
                Bounds = WindowState == FormWindowState.Normal
                    ? Bounds
                    : RestoreBounds,
                Maximized = WindowState == FormWindowState.Maximized,
            };
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(state));
        }
        catch
        {
            // Window memory is a nicety; never block closing over it.
        }
    }

    private void RestoreSavedBounds()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return;
            }

            var state = JsonSerializer.Deserialize<SavedWindow>(
                File.ReadAllText(SettingsPath));
            if (state is null || state.Bounds.Width < 200 || state.Bounds.Height < 200)
            {
                return;
            }

            // Only restore if the saved spot is still on a connected screen.
            foreach (var screen in Screen.AllScreens)
            {
                if (!screen.WorkingArea.IntersectsWith(state.Bounds))
                {
                    continue;
                }

                StartPosition = FormStartPosition.Manual;
                Bounds = state.Bounds;
                if (state.Maximized)
                {
                    WindowState = FormWindowState.Maximized;
                }

                return;
            }
        }
        catch
        {
            // Corrupt settings file: fall back to defaults.
        }
    }

    // Previous unofficial builds stored data under %LocalAppData%\MuseDesktop.
    // DeskBridge uses %LocalAppData%\DeskBridge. On first launch, if the new
    // folder is missing and the old one exists, copy it once (token, audit log,
    // window.json, WebView2 profiles) so sign-in and the bridge token survive.
    // The old folder is left in place as a backup. Copy is best-effort; a
    // failure just starts a fresh DeskBridge folder.
    private static string ResolveDataDir()
    {
        // DESKBRIDGE_DATA_DIR relocates the data folder (portable use, or a
        // throw-away folder for tests). No migration happens in that case.
        var custom = Environment.GetEnvironmentVariable("DESKBRIDGE_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(custom) && Path.IsPathFullyQualified(custom))
        {
            return Path.GetFullPath(custom);
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dest = Path.Combine(local, "DeskBridge");
        var src = Path.Combine(local, "MuseDesktop");
        if (Directory.Exists(dest) || !Directory.Exists(src))
        {
            return dest;
        }

        var staging = dest + ".migrating";
        try
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
            CopyDirectory(src, staging);
            Directory.Move(staging, dest);
        }
        catch
        {
            try
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
            catch { /* ignore cleanup failure */ }
        }
        return dest;
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        // Never follow symlinks or junctions found inside the old folder: a
        // planted link must not make the copy pull in (or fill the disk with)
        // some other directory tree.
        foreach (var file in Directory.EnumerateFiles(from))
        {
            if (new FileInfo(file).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: false);
        }
        foreach (var sub in Directory.EnumerateDirectories(from))
        {
            if (new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            CopyDirectory(sub, Path.Combine(to, Path.GetFileName(sub)));
        }
    }

    private sealed class SavedWindow
    {
        public Rectangle Bounds { get; set; }
        public bool Maximized { get; set; }
    }
}
