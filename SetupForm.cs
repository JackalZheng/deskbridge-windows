using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MuseDesktop;

/// <summary>
/// "Get DeskBridge ready": shows what is in place (Tailscale, the bridge,
/// OpenSSH Server) and offers the two actions that fix what is missing.
/// Shown on the first start and from the tray menu or the Bridge status window.
/// </summary>
internal sealed class SetupForm : Form
{
    private readonly BridgeServer? _bridge;
    private readonly Dictionary<string, (Label Status, Label Detail)> _rows = new();
    private readonly Button _getTailscale;
    private readonly Button _setupSsh;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 5000 };
    private static readonly Font RegularFont = new("Segoe UI", 9f);
    private static readonly Font BoldFont = new("Segoe UI", 9f, FontStyle.Bold);
    private static readonly Font TitleFont = new("Segoe UI", 10f, FontStyle.Bold);
    private static readonly Font HeadingFont = new("Segoe UI", 13f, FontStyle.Bold);
    private bool _busy;
    private bool _snapshotMode;

    private static readonly (string Id, string Title)[] RowDefs =
    {
        ("tailscale_installed", "Tailscale is installed"),
        ("tailscale_connected", "Tailscale is connected"),
        ("bridge_listening", "DeskBridge is listening"),
        ("sshd", "OpenSSH Server (sshd) is running"),
        ("ssh_authorized_keys", "sshd will read Muse's key from the right file"),
    };

    public SetupForm(BridgeServer? bridge)
    {
        _bridge = bridge;
        Text = "DeskBridge setup";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = RegularFont;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // Everything flows from the text, so a different DPI or font size
        // changes the window size instead of clipping the text.
        var gray = Color.FromArgb(70, 70, 70);

        static Label Wrapped(string text, int width, Font font, Color? color = null) => new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(width, 0),
            Font = font,
            ForeColor = color ?? SystemColors.ControlText,
            Margin = new Padding(0),
        };

        var root = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(16),
        };
        var heading = Wrapped("Get DeskBridge ready for Muse", 648, HeadingFont);
        heading.Margin = new Padding(0, 0, 0, 6);
        var intro = Wrapped(
            "Your Muse reaches this PC over Tailscale, a private network. " +
            "Green means ready; orange is a warning; red shows what is missing. Nothing changes until you press a button.",
            648, RegularFont);
        intro.Margin = new Padding(0, 0, 0, 14);
        root.Controls.Add(heading);
        root.Controls.Add(intro);

        foreach (var (id, title) in RowDefs)
        {
            var line = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Margin = new Padding(0, 0, 0, 12),
            };
            var status = new Label
            {
                Text = "...",
                Font = BoldFont,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(84, 26),
                Margin = new Padding(0, 0, 12, 0),
                BorderStyle = BorderStyle.FixedSingle,
            };
            var text = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(0),
            };
            var detail = Wrapped("", 550, RegularFont, gray);
            text.Controls.Add(Wrapped(title, 550, TitleFont));
            text.Controls.Add(detail);
            line.Controls.Add(status);
            line.Controls.Add(text);
            root.Controls.Add(line);
            _rows[id] = (status, detail);
        }

        root.Controls.Add(new Label
        {
            BorderStyle = BorderStyle.Fixed3D,
            AutoSize = false,
            Size = new Size(648, 2),
            Margin = new Padding(0, 0, 0, 14),
        });

        TableLayoutPanel ActionRow(Button button, string hint)
        {
            var row = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Margin = new Padding(0, 0, 0, 12),
            };
            button.Size = new Size(200, 36);
            button.Margin = new Padding(0, 0, 14, 0);
            button.Anchor = AnchorStyles.Left;
            var label = Wrapped(hint, 430, RegularFont, gray);
            label.Anchor = AnchorStyles.Left;
            row.Controls.Add(button);
            row.Controls.Add(label);
            return row;
        }

        _getTailscale = new Button { Text = "Get Tailscale…" };
        _getTailscale.Click += (_, _) => OpenTailscaleDownload();
        root.Controls.Add(ActionRow(_getTailscale,
            "Opens the Tailscale download page. Install it, sign in, then press Re-check."));

        _setupSsh = new Button { Text = "Set up Muse connection…" };
        _setupSsh.Click += (_, _) => RunSshSetup();
        root.Controls.Add(ActionRow(_setupSsh,
            "One Windows permission prompt, then paste the public key your Muse gave you. " +
            "Turns on OpenSSH Server, opens port 22 to Tailscale only, and adds the key to the file sshd actually reads (not ~/.ssh/authorized_keys if this account is an administrator)."));

        var recheck = new Button { Text = "Re-check", Size = new Size(120, 32), Margin = new Padding(0) };
        recheck.Click += async (_, _) => await RefreshAsync(refreshAddresses: true);
        var close = new Button
        {
            Text = "Close",
            Size = new Size(120, 32),
            Margin = new Padding(0),
            DialogResult = DialogResult.OK,
        };
        var bottom = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            MinimumSize = new Size(648, 0),
            Margin = new Padding(0, 4, 0, 0),
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(recheck, 0, 0);
        bottom.Controls.Add(close, 2, 0);
        root.Controls.Add(bottom);

        Controls.Add(root);
        AcceptButton = close;
        CancelButton = close;

        _timer.Tick += async (_, _) => await RefreshAsync(refreshAddresses: false);
        Shown += async (_, _) =>
        {
            if (_snapshotMode) return;
            await RefreshAsync(refreshAddresses: true);
            _timer.Start();
        };
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _timer.Dispose();
        base.OnFormClosed(e);
    }

    private async Task RefreshAsync(bool refreshAddresses)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var bridge = _bridge;
            var items = await Task.Run(() =>
            {
                if (refreshAddresses) bridge?.RefreshAddresses();
                return SetupChecks.Run(bridge);
            });
            if (!IsDisposed) Apply(items);
        }
        catch
        {
            // A failed check just leaves the previous result on screen.
        }
        finally
        {
            _busy = false;
        }
    }

    private void Apply(IReadOnlyList<CheckItem> items)
    {
        foreach (var item in items)
        {
            if (!_rows.TryGetValue(item.Id, out var row)) continue;
            row.Status.Text = item.State switch
            {
                CheckState.Ok => "OK",
                CheckState.Warn => "CHECK",
                _ => "MISSING",
            };
            row.Status.ForeColor = Color.White;
            row.Status.BackColor = item.State switch
            {
                CheckState.Ok => Color.FromArgb(34, 139, 34),
                CheckState.Warn => Color.FromArgb(204, 120, 0),
                _ => Color.FromArgb(192, 40, 40),
            };
            row.Detail.Text = item.Detail;
        }
        foreach (var item in items)
        {
            if (item.Id == "tailscale_installed")
            {
                _getTailscale.Font = item.State == CheckState.Ok ? RegularFont : BoldFont;
            }
        }
    }

    /// <summary>
    /// Fills in the given results and saves the window as a PNG. The window is
    /// opened far off-screen for a moment (a window that was never shown does
    /// not paint its controls), so nobody sees it.
    /// </summary>
    internal void RenderSnapshot(IReadOnlyList<CheckItem> items, string pngPath)
    {
        _snapshotMode = true;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000);
        ShowInTaskbar = false;
        Show();
        Apply(items);
        PerformLayout();
        Application.DoEvents();
        // Paint the client area control by control onto the form's background.
        using var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(BackColor);
            foreach (Control c in Controls)
            {
                using var part = new Bitmap(c.Width, c.Height);
                c.DrawToBitmap(part, new Rectangle(0, 0, c.Width, c.Height));
                g.DrawImage(part, c.Location);
            }
        }
        bitmap.Save(pngPath, System.Drawing.Imaging.ImageFormat.Png);
        _timer.Stop();
        Close();
    }

    private static void OpenTailscaleDownload()
    {
        try
        {
            Process.Start(new ProcessStartInfo(SetupChecks.TailscaleDownloadUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not open the browser. Go to " + SetupChecks.TailscaleDownloadUrl +
                            "\n\nDetails: " + ex.Message, "DeskBridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // Starts helpers\setup-ssh.ps1 with a UAC prompt (the script needs
    // administrator rights to install and configure sshd). The elevated
    // window asks for the key and shows a summary when it is done.
    private void RunSshSetup()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "helpers", "setup-ssh.ps1");
        if (!File.Exists(script))
        {
            MessageBox.Show(this, "The setup script is missing:\n" + script +
                            "\n\nReinstall DeskBridge, or follow the manual steps in SETUP.md.",
                            "DeskBridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var answer = MessageBox.Show(this,
            "This will ask Windows for administrator permission once, then:\n\n" +
            "  • install OpenSSH Server if it is missing and start it\n" +
            "  • allow port 22 only from your Tailscale network (100.64.0.0/10)\n" +
            "  • add the public SSH key you paste to this PC's allowed keys\n\n" +
            "Script: " + script + "\n\n" +
            "Run it only if you trust this DeskBridge folder. Continue?",
            "DeskBridge setup", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.OK) return;

        try
        {
            var user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -TargetUser \"" + user + "\"",
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Environment.SystemDirectory,
            };
            Process.Start(psi)?.Dispose();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user declined the permission prompt. Nothing was changed.
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not start the setup: " + ex.Message, "DeskBridge",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
