using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DCSNavLink.Server;

/// <summary>Tray icon + context menu. No window is shown unless the user asks for one.</summary>
public sealed class TrayApp : ApplicationContext
{
    readonly AppSettings _settings;
    readonly DcsBridge _dcs;
    readonly TabletServer _server;
    readonly KneeboardService _kneeboard;
    readonly Discovery _discovery;
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _statusItem, _tabletsItem, _autostartItem;
    readonly SynchronizationContext _ui;

    public TrayApp(AppSettings settings)
    {
        _settings = settings;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _dcs = new DcsBridge();
        _kneeboard = new KneeboardService(_dcs, settings);
        _server = new TabletServer(settings, _dcs, _kneeboard);
        _discovery = new Discovery(settings);

        _statusItem = new ToolStripMenuItem("DCS: waiting for hook") { Enabled = false };
        _tabletsItem = new ToolStripMenuItem("Tablets: 0") { Enabled = false };
        _autostartItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleAutostart()) { Checked = IsAutostart() };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem, _tabletsItem, new ToolStripSeparator(),
            new ToolStripMenuItem("Settings && password...", null, (_, _) => ShowSettings()),
            new ToolStripMenuItem("Install / update DCS hook", null, (_, _) => MessageBox.Show(HookInstaller.Install(_settings), "DCSNavLink")),
            new ToolStripMenuItem("Check DCS hooks", null, (_, _) => CheckHooksInteractive()),
            new ToolStripMenuItem("Open plan files folder", null, (_, _) =>
            {
                Directory.CreateDirectory(_settings.DataDir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_settings.DataDir) { UseShellExecute = true });
            }),
            new ToolStripMenuItem("Open log", null, (_, _) => OpenLog()),
            _autostartItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()),
        });

        _icon = new NotifyIcon { Icon = MakeIcon(Color.Gray), Text = "DCSNavLink", ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => ShowSettings();

        _dcs.StatusReceived += _ => _ui.Post(_ => RefreshStatus(), null);
        _server.ClientsChanged += () => _ui.Post(_ => RefreshStatus(), null);
        _server.Start();

        _ = CheckHooksAtStartup(); // every start, so also right after an update
        if (!_settings.HasPassword) ShowSettings();

        // cheap 5 s timer only to grey the icon out when DCS goes away
        var t = new System.Windows.Forms.Timer { Interval = 5000 };
        t.Tick += (_, _) => RefreshStatus();
        t.Start();
        RefreshStatus();
    }

    Color _lastColor = Color.Empty;

    void RefreshStatus()
    {
        var s = _dcs.Status;
        string dcs = _dcs.Online ? $"DCS: {s!.Model}{(s.F10 ? " (F10 map)" : "")}{(s.Busy ? $" entering {s.CmdIndex}/{s.CmdCount}" : "")}"
                   : _dcs.HookAlive ? "DCS: no aircraft"
                   : _dcs.GuiHookAlive ? "DCS running, export script NOT active (see dcs.log)"
                   : "DCS: not running / hooks not loaded";
        _statusItem.Text = dcs;
        _tabletsItem.Text = $"Tablets: {_server.ClientCount}";
        var color = _dcs.Online ? (_server.ClientCount > 0 ? Color.LimeGreen : Color.Orange) : Color.Gray;
        if (color != _lastColor)
        {
            var old = _icon.Icon;
            _icon.Icon = MakeIcon(color);
            old?.Dispose();
            _lastColor = color;
        }
        var tip = $"DCSNavLink - {dcs} - tablets {_server.ClientCount}";
        _icon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    /// <summary>
    /// Runs at every start, so also right after an update: Export.lua and the hook files are compared with this version
    /// in every profile where DCSNavLink is installed and repaired when needed (e.g. another installer rewrote Export.lua).
    /// </summary>
    async Task CheckHooksAtStartup()
    {
        string version = typeof(TrayApp).Assembly.GetName().Version?.ToString(3) ?? "?";
        bool updated = _settings.LastRunVersion != null && _settings.LastRunVersion != version;
        if (updated) Log.Info($"Updated from {_settings.LastRunVersion} to {version}");
        _settings.LastRunVersion = version;
        _settings.Save();

        List<string> report = new();
        int fixedCount = 0;
        await Task.Run(() => fixedCount = HookInstaller.RepairInstalled(_settings, out report));
        _ui.Post(_ =>
        {
            if (fixedCount > 0)
                _icon.ShowBalloonTip(8000, "DCSNavLink",
                    $"{(updated ? $"Updated to {version}. " : "")}Repaired Export.lua / DCS hooks in {fixedCount} profile(s). Restart a running mission to load them. Details: tray menu > Check DCS hooks.",
                    ToolTipIcon.Info);
            else if (report.Count > 0 && report.All(r => r.Contains("not installed")))
                _icon.ShowBalloonTip(5000, "DCSNavLink", "DCS hook not installed yet. Right-click the tray icon > Install / update DCS hook.", ToolTipIcon.Info);
        }, null);
    }

    void CheckHooksInteractive()
    {
        var checks = HookInstaller.Check(_settings);
        if (checks.Count == 0) { MessageBox.Show("No DCS Saved Games folder found.", "DCSNavLink"); return; }
        var text = string.Join(Environment.NewLine + Environment.NewLine, checks.Select(c =>
            c.Profile + Environment.NewLine + (c.Ok ? "  OK: Export.lua and hooks are up to date"
                : string.Concat(c.Issues.Select(i => "  - " + i + Environment.NewLine)).TrimEnd())));
        if (checks.All(c => c.Ok)) { MessageBox.Show(text, "DCSNavLink: DCS hooks"); return; }
        if (MessageBox.Show(text + Environment.NewLine + Environment.NewLine + "Repair now? (Export.lua is edited, other tools' lines are kept.)",
                "DCSNavLink: DCS hooks", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            MessageBox.Show(HookInstaller.Install(_settings), "DCSNavLink");
    }

    void ShowSettings()
    {
        using var f = new SettingsForm(_settings, LocalAddresses());
        f.ShowDialog();
    }

    static void OpenLog()
    {
        if (File.Exists(Log.FilePath)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
    }

    static bool IsAutostart() => Core.Install.WindowsIntegration.IsAutostart();

    void ToggleAutostart()
    {
        Core.Install.WindowsIntegration.SetAutostart(Environment.ProcessPath!, !IsAutostart());
        _autostartItem.Checked = IsAutostart();
    }

    public static List<string> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address.ToString())
            .ToList();

    static readonly Lazy<Bitmap> TrayArt = new(() =>
        new Bitmap(typeof(TrayApp).Assembly.GetManifestResourceStream("tray-64.png")!));

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);

    /// <summary>The badge at the tray's DPI size with a status dot (green / orange / grey) in the lower-right corner.</summary>
    static Icon MakeIcon(Color status)
    {
        int size = SystemInformation.SmallIconSize.Width; // 16 at 100 %, 20/24/32 at higher scaling
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(TrayArt.Value, 0, 0, size, size);
            float d = Math.Max(6f, size * 0.42f);
            var dot = new RectangleF(size - d, size - d, d - 0.5f, d - 0.5f);
            using var fill = new SolidBrush(status);
            using var edge = new Pen(Color.FromArgb(0x16, 0x27, 0x4B), Math.Max(1f, size / 16f));
            g.FillEllipse(fill, dot);
            g.DrawEllipse(edge, dot);
        }
        IntPtr h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone(); // owns its own copy; the GDI handle is released below
        }
        finally { DestroyIcon(h); }
    }

    /// <summary>Title-bar icon for the app's windows.</summary>
    public static Icon WindowIcon => new(typeof(TrayApp).Assembly.GetManifestResourceStream("app.ico")!);

    protected override void ExitThreadCore()
    {
        _icon.Visible = false;
        _server.Dispose();
        _kneeboard.Dispose();
        _discovery.Dispose();
        _dcs.Dispose();
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
