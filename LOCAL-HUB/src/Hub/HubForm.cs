using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using LocalAiServer.Api;
using LocalAiServer.Application;
using LocalAiServer.Application.Abstractions;
using LocalAiServer.Application.Services;

namespace LocalAiServer.Hub;

/// <summary>
/// The host window: status, the pairing QR (shared with the dashboard), approval prompts, Start/Stop AI and "Open dashboard".
/// Everything technical (models, settings, logs) lives in the dashboard; this window stays simple on purpose.
/// </summary>
internal sealed class HubForm : Form
{
    private static readonly Color Accent = Color.FromArgb(15, 118, 110);
    private static readonly Color Ink = Color.FromArgb(28, 33, 38);
    private static readonly Color Muted = Color.FromArgb(96, 104, 112);
    private static readonly Color Canvas = Color.FromArgb(248, 248, 246);

    private readonly WebApplication _app;
    private readonly bool _startMinimized;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Ink, Font = new Font("Segoe UI Semibold", 11f) };
    private readonly Label _ai = new() { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(380, 0) };
    private readonly Label _devices = new() { AutoSize = true, ForeColor = Muted };
    private readonly Label _addresses = new() { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(380, 0) };
    private readonly Button _startStop = MakeButton("Start AI", primary: true);
    private readonly Button _dashboard = MakeButton("Open dashboard", primary: false);
    private readonly FlowLayoutPanel _approvals = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Top };
    private readonly PictureBox _qr = new() { SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(260, 260), BackColor = Color.White };
    private readonly Label _code = new() { AutoSize = true, ForeColor = Ink, Font = new Font("Consolas", 20f, FontStyle.Bold) };
    private readonly Label _expires = new() { AutoSize = true, ForeColor = Muted };
    private readonly Label _qrHint = new() { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(280, 0) };
    private readonly HashSet<string> _announced = new();
    private PairingTicket? _ticket;
    private bool _started;
    private bool _quitting;
    private bool _busy;

    public HubForm(WebApplication app, bool startMinimized)
    {
        _app = app;
        _startMinimized = startMinimized;
        Text = "Local AI Server";
        Icon = AppIcon.Create();
        BackColor = Canvas;
        ClientSize = new Size(820, 560);
        MinimumSize = new Size(760, 520);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);

        _tray = new NotifyIcon { Icon = Icon, Text = "Local AI Server", Visible = true, ContextMenuStrip = BuildTrayMenu() };
        _tray.DoubleClick += (_, _) => ShowFromTray();
        BuildLayout();
        _timer.Tick += async (_, _) => await RefreshAsync();
        _startStop.Click += async (_, _) => await StartStopAsync();
        _dashboard.Click += (_, _) => OpenDashboard();
    }

    private static Button MakeButton(string text, bool primary)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, Padding = new Padding(14, 6, 14, 6), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink, Margin = new Padding(0, 0, 8, 0),
        };
        b.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(210, 210, 205);
        return b;
    }

    private void BuildLayout()
    {
        var title = new Label { Text = "Local AI Server", AutoSize = true, ForeColor = Ink, Font = new Font("Segoe UI Semibold", 18f), Margin = new Padding(0, 0, 0, 4) };
        var subtitle = new Label
        {
            Text = "This computer runs the AI. Phones, tablets and other computers on the same Wi-Fi can use it after pairing.",
            AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = Muted, Margin = new Padding(0, 0, 0, 18),
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 14, 0, 14), WrapContents = false };
        buttons.Controls.AddRange(new Control[] { _startStop, _dashboard });
        var approvalsTitle = new Label { Text = "Waiting for approval", AutoSize = true, ForeColor = Ink, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(0, 8, 0, 4) };

        var left = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(28, 24, 12, 16) };
        foreach (var c in new Control[] { title, subtitle, _status, _ai, _devices, _addresses, buttons, approvalsTitle, _approvals })
        {
            if (c.Margin == Padding.Empty || c.Margin == new Padding(3)) c.Margin = new Padding(0, 2, 0, 2);
            left.Controls.Add(c);
        }
        _approvals.Controls.Add(new Label { Text = "No devices are waiting.", AutoSize = true, ForeColor = Muted });

        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Color.White, Padding = new Padding(20),
            Margin = new Padding(0, 24, 28, 0),
        };
        var scan = new Label { Text = "Scan from your device", AutoSize = true, ForeColor = Ink, Font = new Font("Segoe UI Semibold", 12f), Margin = new Padding(0, 0, 0, 8) };
        var newCode = MakeButton("New code", primary: false);
        newCode.Margin = new Padding(0, 10, 0, 0);
        newCode.Click += async (_, _) => await NewTicketAsync(force: true);
        card.Controls.AddRange(new Control[] { scan, _qr, _qrHint, _code, _expires, newCode });

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.Controls.Add(left, 0, 0);
        grid.Controls.Add(card, 1, 0);
        Controls.Add(grid);
    }

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show", null, (_, _) => ShowFromTray());
        menu.Items.Add("Open dashboard", null, (_, _) => OpenDashboard());
        menu.Items.Add("Open online dashboard", null, (_, _) => OpenOnlineDashboard(copyOnly: false));
        menu.Items.Add("Copy online dashboard link (private)", null, (_, _) => OpenOnlineDashboard(copyOnly: true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit Local AI Server", null, async (_, _) => await QuitAsync());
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
        _status.Text = "Starting...";
        try
        {
            await _app.StartAsync();
            _started = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "The server could not start:\n\n" + ex.Message + "\n\nIs another copy already using port 47800?", "Local AI Server",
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
            var settings = await _app.Services.GetRequiredService<SettingsService>().GetAsync();
            var coordinator = _app.Services.GetRequiredService<RuntimeCoordinator>();
            var status = _app.Services.GetRequiredService<ServerStatusService>();
            var catalog = _app.Services.GetRequiredService<IModelCatalog>();
            var devices = await _app.Services.GetRequiredService<IDeviceRegistry>().ListAsync(CancellationToken.None);
            var queue = _app.Services.GetRequiredService<InferenceQueue>();
            var rt = coordinator.Status;
            var model = settings.ActiveModelId is { } id ? catalog.Find(id) : null;

            _status.Text = $"● {settings.ServerName} is online";
            _status.ForeColor = Color.FromArgb(21, 128, 61);
            _ai.Text = rt.State switch
            {
                _ when model is null => "AI: no model installed yet. Open the dashboard and choose Fast, Balanced or Best Quality.",
                RuntimeState.Ready => $"AI: ready, {model.DisplayName} model on {(rt.Accelerator == "GPU" ? rt.AcceleratorDevice : "the processor")}"
                                      + (queue.Running + queue.Waiting > 0 ? $"  ·  running {queue.Running}, waiting {queue.Waiting}" : ""),
                RuntimeState.Starting => $"AI: starting the {model.DisplayName} model...",
                RuntimeState.Error => "AI: " + FriendlyErrors.For(rt.LastError ?? RuntimeErrors.InferenceFailed),
                _ => $"AI: stopped ({model.DisplayName} model installed).",
            };
            _startStop.Text = model is null ? "Choose a model" : rt.State is RuntimeState.Ready or RuntimeState.Starting ? "Stop AI" : "Start AI";
            _startStop.Enabled = rt.State != RuntimeState.Starting;
            _devices.Text = $"Paired devices: {devices.Count(d => d.IsActive)}";
            var urls = status.Urls();
            _addresses.Text = "Address: " + string.Join("  ·  ", urls.Take(1).Concat(urls.Where(u => u.Contains(".local:"))));

            if (_ticket is null || !_app.Services.GetRequiredService<PairingService>().IsSessionOpen(_ticket.SessionId)) await NewTicketAsync(force: false);
            var left = _ticket!.ExpiresAt - DateTimeOffset.UtcNow;
            _expires.Text = left > TimeSpan.Zero ? $"Code valid for {left.Minutes}:{left.Seconds:00}" : "Refreshing...";
            RenderApprovals();
        }
        finally { _busy = false; }
    }

    private async Task NewTicketAsync(bool force)
    {
        var pairing = _app.Services.GetRequiredService<PairingService>();
        _ticket = force ? await pairing.StartSessionAsync("host") : await pairing.GetOrStartSessionAsync("host");
        var url = LocalAiServer.Api.Endpoints.AdminEndpoints.PairingUrl(_app.Services.GetRequiredService<ServerStatusService>().PreferredUrl(), _ticket.LinkCode,
            _app.Services.GetRequiredService<IRemoteAccess>().HostId);
        var png = _app.Services.GetRequiredService<IQrCodeRenderer>().Png(url, 8);
        var old = _qr.Image;
        using (var ms = new MemoryStream(png)) _qr.Image = new Bitmap(Image.FromStream(ms));
        old?.Dispose();
        _code.Text = _ticket.ManualCode.Length == 8 ? _ticket.ManualCode[..4] + "-" + _ticket.ManualCode[4..] : _ticket.ManualCode;
        var baseUrl = _app.Services.GetRequiredService<ServerStatusService>().Urls().FirstOrDefault() ?? new Uri(url).GetLeftPart(UriPartial.Authority);
        _qrHint.Text = $"No camera? Open {baseUrl} on the device (anywhere in the world) and enter this pairing key:";
    }

    private void RenderApprovals()
    {
        var pending = _app.Services.GetRequiredService<PairingService>().Pending();
        var ids = string.Join(",", pending.Select(p => p.RequestId));
        if ((string?)_approvals.Tag == ids) return;
        _approvals.Tag = ids;
        _approvals.SuspendLayout();
        _approvals.Controls.Clear();
        if (pending.Count == 0) _approvals.Controls.Add(new Label { Text = "No devices are waiting.", AutoSize = true, ForeColor = Muted });
        foreach (var p in pending)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Padding = new Padding(10, 8, 10, 8), Margin = new Padding(0, 0, 0, 6) };
            var label = new Label
            {
                Text = $"“{p.DeviceName}” ({p.Platform}{(p.Address is null ? "" : ", " + p.Address)}) wants to connect",
                AutoSize = true, MaximumSize = new Size(240, 0), ForeColor = Ink, Margin = new Padding(0, 6, 10, 0),
            };
            var approve = MakeButton("Approve", primary: true);
            var deny = MakeButton("Deny", primary: false);
            approve.Click += async (_, _) => { await _app.Services.GetRequiredService<PairingService>().ApproveAsync(p.RequestId, "host"); await RefreshAsync(); };
            deny.Click += async (_, _) => { await _app.Services.GetRequiredService<PairingService>().DenyAsync(p.RequestId, "host"); await RefreshAsync(); };
            row.Controls.AddRange(new Control[] { label, approve, deny });
            _approvals.Controls.Add(row);
            if (_announced.Add(p.RequestId))
                _tray.ShowBalloonTip(5000, "Device wants to connect", $"“{p.DeviceName}” is asking to use this computer's AI. Open Local AI Server to approve.", ToolTipIcon.Info);
        }
        _approvals.ResumeLayout();
    }

    private async Task StartStopAsync()
    {
        var coordinator = _app.Services.GetRequiredService<RuntimeCoordinator>();
        var settings = await _app.Services.GetRequiredService<SettingsService>().GetAsync();
        if (settings.ActiveModelId is null)
        {
            OpenDashboard(); // the AI page explains Fast / Balanced / Best Quality and asks before downloading
            return;
        }
        _startStop.Enabled = false;
        try
        {
            if (coordinator.Status.State is RuntimeState.Ready or RuntimeState.Starting) await coordinator.StopAsync("host", CancellationToken.None);
            else await coordinator.StartAsync("host", CancellationToken.None);
        }
        catch (Exception e) when (e is RuntimeException or AppException)
        {
            MessageBox.Show(this, e.Message, "Local AI Server", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { await RefreshAsync(); }
    }

    private void OpenDashboard()
    {
        if (!_started) return;
        Process.Start(new ProcessStartInfo(LocalAiServerApp.DashboardUrl(_app)) { UseShellExecute = true });
    }

    /// <summary>The cloud dashboard for this computer. The link contains the admin key: whoever has it can manage this computer.</summary>
    private void OpenOnlineDashboard(bool copyOnly)
    {
        if (!_started) return;
        if (LocalAiServerApp.OnlineDashboardUrl(_app) is not { } url)
        {
            MessageBox.Show(this, "Internet access is off. Turn it on in the dashboard: Settings → Internet access.", "Local AI Server",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!copyOnly)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return;
        }
        Clipboard.SetText(url);
        MessageBox.Show(this, "The private link to manage this computer from anywhere was copied.\n\nKeep it secret: anyone with it can manage this computer.",
            "Local AI Server", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            _tray.ShowBalloonTip(3000, "Still running", "Local AI Server keeps serving your devices. Right-click the tray icon to quit.", ToolTipIcon.None);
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

/// <summary>"Start with Windows": an HKCU Run entry (per user, no administrator rights) that starts the hub minimised in the tray.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "LocalAIServer";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(Name, $"\"{Environment.ProcessPath}\" --minimized");
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
    }
}

/// <summary>The app icon, drawn in code (a rounded tile with three linked nodes: one computer serving several devices).</summary>
internal static class AppIcon
{
    public static Icon Create()
    {
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            const int r = 14;
            path.AddArc(0, 0, r * 2, r * 2, 180, 90);
            path.AddArc(63 - r * 2, 0, r * 2, r * 2, 270, 90);
            path.AddArc(63 - r * 2, 63 - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(0, 63 - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(15, 118, 110));
            g.FillPath(fill, path);
            using var pen = new Pen(Color.White, 4f);
            var hub = new PointF(32, 26);
            foreach (var p in new[] { new PointF(14, 48), new PointF(32, 50), new PointF(50, 48) }) g.DrawLine(pen, hub, p);
            using var white = new SolidBrush(Color.White);
            g.FillEllipse(white, 22, 16, 20, 20);
            foreach (var p in new[] { new PointF(14, 48), new PointF(32, 50), new PointF(50, 48) }) g.FillEllipse(white, p.X - 6, p.Y - 6, 12, 12);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
