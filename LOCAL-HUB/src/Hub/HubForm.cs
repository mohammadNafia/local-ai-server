using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using LocalAiServer.Api;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;

namespace LocalAiServer.Hub;

/// <summary>
/// The host window. It answers the three questions a new owner has, in order: is this computer online, is there an AI model (and what to do
/// if not), and how do I connect my phone (address + key + QR, with approvals right here). Everything technical lives in the dashboard.
/// Arabic or English (right-to-left for Arabic), in the Miles colours.
/// </summary>
internal sealed class HubForm : Form
{
    // Miles identity: Night, Signal, Paper
    private static readonly Color Night = Color.FromArgb(0x10, 0x20, 0x2F);
    private static readonly Color Signal = Color.FromArgb(0xFF, 0x5B, 0x24);
    private static readonly Color Paper = Color.FromArgb(0xF6, 0xF2, 0xEA);
    private static readonly Color Muted = Color.FromArgb(0x5B, 0x66, 0x70);
    private static readonly Color Ok = Color.FromArgb(0x1F, 0x8A, 0x4C);
    private static readonly Color Line = Color.FromArgb(0xE3, 0xDC, 0xCF);

    private readonly WebApplication _app;
    private readonly bool _startMinimized;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    // live controls (kept across language switches; the layout around them is rebuilt)
    private readonly Label _netDot = Dot(), _modelDot = Dot(), _devDot = Dot();
    private readonly Label _net = Body(), _model = Body(), _devices = Body();
    private readonly ProgressBar _progress = new() { Width = 340, Height = 8, Visible = false, Margin = new Padding(0, 4, 0, 0) };
    private readonly Button _primary = MakeButton(primary: true);
    private readonly Button _dashboard = MakeButton(primary: false);
    private readonly Button _lang = MakeButton(primary: false);
    private readonly FlowLayoutPanel _approvals = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
    // the device-app address wraps instead of being cut off (the cloud address is long), and is always left-to-right
    private readonly Label _address = new()
    {
        AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = Night, BackColor = Paper, Padding = new Padding(8, 6, 8, 6),
        Font = new Font("Segoe UI Semibold", 10.5f), RightToLeft = RightToLeft.No, Margin = new Padding(0, 4, 0, 4),
    };
    private readonly Button _copy = MakeButton(primary: false);
    private readonly Label _code = new() { AutoSize = true, ForeColor = Night, Font = new Font("Consolas", 26f, FontStyle.Bold), RightToLeft = RightToLeft.No, Margin = new Padding(0, 2, 0, 0) };
    private readonly Label _expires = Body();
    private readonly PictureBox _qr = new() { SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(150, 150), BackColor = Color.White, Margin = new Padding(0, 4, 0, 0) };
    private readonly Button _newCode = MakeButton(primary: false);

    private readonly HashSet<string> _announced = new();
    private PairingTicket? _ticket;
    private string _primaryAction = "";
    private bool _started, _quitting, _busy;

    public HubForm(WebApplication app, bool startMinimized)
    {
        _app = app;
        _startMinimized = startMinimized;
        Icon = AppIcon.Create();
        BackColor = Paper;
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(860, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.75f);

        _tray = new NotifyIcon { Icon = Icon, Text = "Miles", Visible = true };
        _tray.DoubleClick += (_, _) => ShowFromTray();
        _tray.BalloonTipClicked += (_, _) => ShowFromTray();
        _timer.Tick += async (_, _) => await RefreshAsync();
        _primary.Click += async (_, _) => await PrimaryAsync();
        _dashboard.Click += (_, _) => OpenDashboard();
        _newCode.Click += async (_, _) => await NewTicketAsync(force: true);
        _copy.Click += (_, _) => { if (_address.Text.Length > 0) { Clipboard.SetText(_address.Text); _copy.Text = T.Get("btn.copied"); } };
        _lang.Click += async (_, _) => { T.Toggle(); BuildLayout(); await RefreshAsync(); };
        BuildLayout();
    }

    private static Label Dot() => new() { AutoSize = true, Text = "●", Font = new Font("Segoe UI", 12f), ForeColor = Line, Margin = new Padding(0, 0, 0, 0) };
    private static Label Body() => new() { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(380, 0), Margin = new Padding(0, 2, 0, 0) };

    private static Button MakeButton(bool primary)
    {
        var b = new Button
        {
            AutoSize = true, Padding = new Padding(14, 7, 14, 7), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = primary ? Signal : Color.White, ForeColor = primary ? Color.White : Night, Margin = new Padding(0, 0, 8, 0),
            Font = new Font("Segoe UI Semibold", 9.75f),
        };
        b.FlatAppearance.BorderColor = primary ? Signal : Night;
        b.FlatAppearance.BorderSize = primary ? 0 : 1;
        return b;
    }

    /// <summary>(Re)builds the window in the current language. The live controls above are re-parented, not recreated.</summary>
    private void BuildLayout()
    {
        SuspendLayout();
        foreach (Control c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); }
        Text = T.Get("app.name");
        RightToLeft = T.Rtl ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = T.Rtl;
        _tray.ContextMenuStrip?.Dispose();
        _tray.ContextMenuStrip = BuildTrayMenu();
        _dashboard.Text = T.Get("btn.dashboard");
        _lang.Text = T.Get("lang");
        _copy.Text = T.Get("btn.copy");
        _newCode.Text = T.Get("btn.newCode");
        _approvals.Tag = null; // re-render rows in the new language

        var title = new Label { Text = T.Get("app.name"), AutoSize = true, ForeColor = Night, Font = new Font("Segoe UI Semibold", 22f), Margin = new Padding(0, 0, 0, 2) };
        var subtitle = new Label { Text = T.Get("app.subtitle"), AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = Muted, Margin = new Padding(0, 0, 0, 16) };

        var left = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(28, 22, 12, 16) };
        var head = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        head.Controls.AddRange([title, _lang]);
        _lang.Margin = new Padding(16, 8, 0, 0);
        left.Controls.Add(head);
        left.Controls.Add(subtitle);
        left.Controls.Add(Step(_netDot, "step.internet", _net));
        left.Controls.Add(Step(_modelDot, "step.model", _model, _progress));
        left.Controls.Add(Step(_devDot, "step.devices", _devices));

        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 14), WrapContents = false };
        buttons.Controls.AddRange([_primary, _dashboard]);
        left.Controls.Add(buttons);
        left.Controls.Add(new Label { Text = T.Get("approvals.title"), AutoSize = true, ForeColor = Night, Font = new Font("Segoe UI Semibold", 11f), Margin = new Padding(0, 4, 0, 4) });
        left.Controls.Add(_approvals);

        // the "connect your phone" card
        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Color.White, Padding = new Padding(22, 18, 22, 18),
            Margin = new Padding(0, 22, 28, 0),
        };
        card.Paint += (_, e) => { using var p = new Pen(Night, 1.5f); e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1); };
        _copy.Padding = new Padding(8, 2, 8, 2);
        _copy.Margin = new Padding(0, 0, 0, 10);
        card.Controls.AddRange(
        [
            new Label { Text = T.Get("pair.title"), AutoSize = true, ForeColor = Night, Font = new Font("Segoe UI Semibold", 14f), Margin = new Padding(0, 0, 0, 10) },
            new Label { Text = T.Get("pair.step1"), AutoSize = true, ForeColor = Night },
            _address, _copy,
            new Label { Text = T.Get("pair.step2"), AutoSize = true, ForeColor = Night },
            _code, _expires,
            new Label { Text = T.Get("pair.step3"), AutoSize = true, ForeColor = Night, Margin = new Padding(0, 10, 0, 0) },
            new Label { Text = T.Get("pair.orScan"), AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 12, 0, 0) },
            _qr, _newCode,
        ]);
        _newCode.Margin = new Padding(0, 10, 0, 0);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.Controls.Add(left, 0, 0);
        grid.Controls.Add(card, 1, 0);
        Controls.Add(grid);
        ResumeLayout(true);
    }

    /// <summary>One checklist row: a coloured dot, a heading and the live sentence (plus an optional progress bar).</summary>
    private static Control Step(Label dot, string heading, Label body, Control? extra = null)
    {
        var text = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(8, 0, 0, 0) };
        text.Controls.Add(new Label { Text = T.Get(heading), AutoSize = true, ForeColor = Night, Font = new Font("Segoe UI Semibold", 10.5f) });
        text.Controls.Add(body);
        if (extra is not null) text.Controls.Add(extra);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 12) };
        row.Controls.AddRange([dot, text]);
        return row;
    }

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip { RightToLeft = T.Rtl ? RightToLeft.Yes : RightToLeft.No };
        menu.Items.Add(T.Get("tray.show"), null, (_, _) => ShowFromTray());
        menu.Items.Add(T.Get("tray.dashboard"), null, (_, _) => OpenDashboard());
        menu.Items.Add(T.Get("tray.online"), null, (_, _) => OpenOnlineDashboard(copyOnly: false));
        menu.Items.Add(T.Get("tray.copyOnline"), null, (_, _) => OpenOnlineDashboard(copyOnly: true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(T.Get("tray.quit"), null, async (_, _) => await QuitAsync());
        return menu;
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_startMinimized)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
            BeginInvoke(Hide);
        }
        _net.Text = T.Get("net.connecting");
        try
        {
            await _app.StartAsync();
            _started = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, T.Get("start.failed") + "\n\n" + ex.Message + "\n\n" + T.Get("start.port"), T.Get("app.name"),
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            _quitting = true;
            Close();
            return;
        }
        var settings = _app.Services.GetRequiredService<SettingsService>();
        Autostart.Apply((await settings.GetAsync()).StartWithWindows);
        settings.Changed += (_, after) => Autostart.Apply(after.StartWithWindows);
        await NewTicketAsync(force: false);
        await RefreshAsync();
        _timer.Start();
    }

    private async Task RefreshAsync()
    {
        if (!_started || _busy) return;
        _busy = true;
        try
        {
            var sp = _app.Services;
            var settings = await sp.GetRequiredService<SettingsService>().GetAsync();
            var coordinator = sp.GetRequiredService<RuntimeCoordinator>();
            var catalog = sp.GetRequiredService<IModelCatalog>();
            var remote = sp.GetRequiredService<IRemoteAccess>();
            var devices = await sp.GetRequiredService<IDeviceRegistry>().ListAsync(CancellationToken.None);
            var queue = sp.GetRequiredService<InferenceQueue>();
            var rt = coordinator.Status;
            var model = settings.ActiveModelId is { } id ? catalog.Find(id) : null;

            // 1. internet
            (_net.Text, _netDot.ForeColor) = remote.State switch
            {
                "connected" => (T.Get("net.connected"), Ok),
                "off" => (T.Get("net.off"), Muted),
                "error" => (T.Get("net.error"), Signal),
                _ => (T.Get("net.connecting"), Line),
            };

            // 2. model: a running download first (that is what the owner is waiting for), then the engine state
            var job = (await sp.GetRequiredService<ModelService>().ListAsync(null, CancellationToken.None)).FirstOrDefault(v => v.Job is { IsActive: true });
            var engineJob = coordinator.EngineJob is { IsActive: true } ej ? ej : null;
            _progress.Visible = job is not null || engineJob is not null;
            if (engineJob is not null && job is null)
            {
                _model.Text = T.Get("model.engine", ("pct", Pct(engineJob)));
                _progress.Value = Pct(engineJob);
                _modelDot.ForeColor = Signal;
            }
            else if (job?.Job is { } j)
            {
                _model.Text = j.Status == "verifying"
                    ? T.Get("model.verifying", ("name", Name(job.Model)))
                    : T.Get("model.downloading", ("name", Name(job.Model)), ("pct", Pct(j)), ("done", FormatSize(j.DoneBytes)), ("total", FormatSize(j.TotalBytes)));
                _progress.Value = Pct(j);
                _modelDot.ForeColor = Signal;
            }
            else if (model is null)
            {
                _model.Text = T.Get("model.none");
                _modelDot.ForeColor = Signal;
            }
            else
            {
                var where = rt.Accelerator == "GPU" ? T.Get("model.gpu") : T.Get("model.cpu");
                _model.Text = rt.State switch
                {
                    RuntimeState.Ready => T.Get("model.ready", ("name", Name(model)), ("where", where))
                                          + (queue.Running + queue.Waiting > 0 ? T.Get("model.busy", ("r", queue.Running), ("w", queue.Waiting)) : ""),
                    RuntimeState.Starting => T.Get("model.starting", ("name", Name(model))),
                    RuntimeState.Error => FriendlyErrors.For(rt.LastError ?? RuntimeErrors.InferenceFailed),
                    _ => T.Get("model.stopped", ("name", Name(model))),
                };
                _modelDot.ForeColor = rt.State == RuntimeState.Ready ? Ok : rt.State == RuntimeState.Error ? Signal : Line;
            }
            _primaryAction = model is null ? "choose" : rt.State is RuntimeState.Ready or RuntimeState.Starting ? "stop" : "start";
            _primary.Text = T.Get("btn." + _primaryAction);
            _primary.Enabled = rt.State != RuntimeState.Starting;

            // 3. devices
            var active = devices.Count(d => d.IsActive);
            _devices.Text = active == 0 ? T.Get("devices.none") : T.Get("devices.some", ("n", active));
            _devDot.ForeColor = active > 0 ? Ok : Line;

            // the address the phone opens: the cloud device app, or the LAN address when internet access is off
            var url = sp.GetRequiredService<ServerStatusService>().Urls().FirstOrDefault() ?? "";
            if (_address.Text != url) { _address.Text = url; _copy.Text = T.Get("btn.copy"); }

            if (_ticket is null || !sp.GetRequiredService<PairingService>().IsSessionOpen(_ticket.SessionId)) await NewTicketAsync(force: false);
            var left = _ticket!.ExpiresAt - DateTimeOffset.UtcNow;
            _expires.Text = left > TimeSpan.Zero ? T.Get("pair.valid", ("m", left.Minutes), ("s", left.Seconds.ToString("00"))) : T.Get("pair.refreshing");
            RenderApprovals();
        }
        finally { _busy = false; }
    }

    /// <summary>The catalog's built-in models by their dashboard names (Arabic in Arabic); added models keep their own name.</summary>
    private static string Name(LocalAiServer.Domain.Catalog.ModelDefinition m) => T.Get("tier." + m.Id) is var n && n != "tier." + m.Id ? n : m.DisplayName;

    private static int Pct(JobProgress j) => j.TotalBytes > 0 ? (int)Math.Clamp(j.DoneBytes * 100 / j.TotalBytes, 0, 100) : 0;

    private static string FormatSize(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (double)(1L << 20):0} MB";

    private async Task NewTicketAsync(bool force)
    {
        var pairing = _app.Services.GetRequiredService<PairingService>();
        _ticket = force ? await pairing.StartSessionAsync("host") : await pairing.GetOrStartSessionAsync("host");
        var url = LocalAiServer.Api.Endpoints.AdminEndpoints.PairingUrl(_app.Services.GetRequiredService<ServerStatusService>().PreferredUrl(), _ticket.LinkCode,
            _app.Services.GetRequiredService<IRemoteAccess>().HostId);
        var png = _app.Services.GetRequiredService<IQrCodeRenderer>().Png(url, 6);
        var old = _qr.Image;
        using (var ms = new MemoryStream(png)) _qr.Image = new Bitmap(Image.FromStream(ms));
        old?.Dispose();
        _code.Text = _ticket.ManualCode.Length == 8 ? _ticket.ManualCode[..4] + "-" + _ticket.ManualCode[4..] : _ticket.ManualCode;
    }

    private void RenderApprovals()
    {
        var pending = _app.Services.GetRequiredService<PairingService>().Pending();
        var ids = string.Join(",", pending.Select(p => p.RequestId));
        if ((string?)_approvals.Tag == ids) return;
        _approvals.Tag = ids;
        _approvals.SuspendLayout();
        _approvals.Controls.Clear();
        if (pending.Count == 0) _approvals.Controls.Add(new Label { Text = T.Get("approvals.none"), AutoSize = true, ForeColor = Muted });
        foreach (var p in pending)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Padding = new Padding(10, 8, 10, 8), Margin = new Padding(0, 0, 0, 6) };
            var label = new Label
            {
                Text = T.Get("approvals.row", ("name", p.DeviceName), ("platform", p.Platform)),
                AutoSize = true, MaximumSize = new Size(230, 0), ForeColor = Night, Margin = new Padding(0, 6, 10, 0),
            };
            var approve = MakeButton(primary: true);
            approve.Text = T.Get("btn.approve");
            var deny = MakeButton(primary: false);
            deny.Text = T.Get("btn.deny");
            approve.Click += async (_, _) => { await _app.Services.GetRequiredService<PairingService>().ApproveAsync(p.RequestId, "host"); await RefreshAsync(); };
            deny.Click += async (_, _) => { await _app.Services.GetRequiredService<PairingService>().DenyAsync(p.RequestId, "host"); await RefreshAsync(); };
            row.Controls.AddRange([label, approve, deny]);
            _approvals.Controls.Add(row);
            if (_announced.Add(p.RequestId))
            {
                _tray.ShowBalloonTip(8000, T.Get("approvals.balloonTitle"), T.Get("approvals.balloon", ("name", p.DeviceName)), ToolTipIcon.Info);
                if (Visible) FlashWindow.Flash(this);
            }
        }
        _approvals.ResumeLayout();
    }

    private async Task PrimaryAsync()
    {
        if (_primaryAction == "choose")
        {
            OpenDashboard("models"); // the Models page suggests a model for this computer and asks before downloading
            return;
        }
        var coordinator = _app.Services.GetRequiredService<RuntimeCoordinator>();
        _primary.Enabled = false;
        try
        {
            if (_primaryAction == "stop") await coordinator.StopAsync("host", CancellationToken.None);
            else await coordinator.StartAsync("host", CancellationToken.None);
        }
        catch (Exception e) when (e is RuntimeException or AppException)
        {
            MessageBox.Show(this, e.Message, T.Get("app.name"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { await RefreshAsync(); }
    }

    private void OpenDashboard(string? page = null)
    {
        if (!_started) return;
        var url = LocalAiServerApp.DashboardUrl(_app);
        if (page is not null) url = url.Replace("/admin#", $"/admin/{page}#");
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    /// <summary>The cloud dashboard for this computer. The link contains the admin key: whoever has it can manage this computer.</summary>
    private void OpenOnlineDashboard(bool copyOnly)
    {
        if (!_started) return;
        if (LocalAiServerApp.OnlineDashboardUrl(_app) is not { } url)
        {
            MessageBox.Show(this, T.Get("online.off"), T.Get("app.name"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!copyOnly)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return;
        }
        Clipboard.SetText(url);
        MessageBox.Show(this, T.Get("online.copied"), T.Get("app.name"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_quitting && e.CloseReason == CloseReason.UserClosing)
        {
            // closing the window keeps the server available to the devices; Quit is in the tray menu
            e.Cancel = true;
            Hide();
            _tray.ShowBalloonTip(3000, T.Get("tray.stillRunning"), T.Get("tray.stillRunningBody"), ToolTipIcon.None);
            return;
        }
        base.OnFormClosing(e);
    }

    private async Task QuitAsync()
    {
        _quitting = true;
        _timer.Stop();
        _tray.Visible = false;
        if (_started)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await _app.StopAsync(cts.Token); } catch (OperationCanceledException) { }
        }
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _tray.Dispose();
            _qr.Image?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Flashes the taskbar button so a waiting approval is noticed even when the window is behind others.</summary>
internal static class FlashWindow
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FLASHWINFO info);

    public static void Flash(Form form)
    {
        var info = new FLASHWINFO { hwnd = form.Handle, dwFlags = 3 | 12, uCount = 5 }; // all + until foreground
        info.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(info);
        FlashWindowEx(ref info);
    }
}
