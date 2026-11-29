using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace XM2wBattery;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--selftest-write"))
        {
            // 1) backup, 2) write identical values back, 3) toggle angle snapping on and off; verify each step by reading back
            var c = MouseConfig.Read();
            if (c is null) { Console.WriteLine("Read failed"); return 1; }
            var orig = c.Original;
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XM2wBattery", "Backups");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, $"selftest-{DateTime.Now:yyyyMMdd-HHmmss}.bin"), orig);
            int Diff(byte[] a, byte[] b) => Enumerable.Range(0, 0x70).Count(i => a[i] != b[i]);

            Console.WriteLine("Step 1: write identical values: " + (c.Apply(force: true) ?? "OK"));
            var r1 = MouseConfig.Read()!; Console.WriteLine($"  differences after read-back: {Diff(r1.B, orig)}");

            r1.AngleSnapping = !r1.AngleSnapping; bool want = r1.AngleSnapping;
            Console.WriteLine($"Step 2: angle snapping -> {want}: " + (r1.Apply() ?? "OK"));
            var r2 = MouseConfig.Read()!; Console.WriteLine($"  read: {r2.AngleSnapping}, other differences: {Diff(r2.B, orig) - 1}");

            r2.AngleSnapping = !want;
            Console.WriteLine($"Step 3: back -> {!want}: " + (r2.Apply() ?? "OK"));
            var r3 = MouseConfig.Read()!; Console.WriteLine($"  differences to original: {Diff(r3.B, orig)}");
            return 0;
        }
        if (args.Length == 2 && args[0] == "--snapshot")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            var f = new SettingsForm { SkipAutoLoad = true, StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), ShowInTaskbar = false };
            f.Shown += async (_, _) => { await f.SnapshotAsync(args[1]); f.Close(); };
            Application.Run(f);
            return 0;
        }
        if (args.Contains("--settings"))
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.Run(new SettingsForm());
            return 0;
        }
        if (args.Contains("--dump-config"))
        {
            var b = Xm2w.ReadConfigBlock();
            if (b is null) { Console.WriteLine("Read failed"); return 1; }
            int last = Array.FindLastIndex(b, x => x != 0);
            for (int i = 0; i <= Math.Max(last, 0x7f); i += 16)
                Console.WriteLine($"{i:X3}: {BitConverter.ToString(b, i, 16).Replace('-', ' ')}");
            return 0;
        }
        if (args.Contains("--probe-all"))
        {
            foreach (var l in Xm2w.ProbeAll()) Console.WriteLine(l);
            return 0;
        }
        if (args.Contains("--probe"))
        {
            var s = Xm2w.Query();
            Console.WriteLine($"Connection={s.Connection} Battery={(s.Percent?.ToString() ?? "-")} Charging={s.Charging} Error={s.Error ?? "-"}");
            return s.Percent is null ? 1 : 0;
        }

        using var mutex = new Mutex(true, @"Local\XM2wBattery_SingleInstance", out bool first);
        if (!first) return 0;

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new TrayApp());
        return 0;
    }
}

internal static class Settings
{
    private const string Key = @"Software\XM2wBattery";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "XM2wBattery";

    public static int IntervalSeconds
    {
        get => (int)(Registry.CurrentUser.OpenSubKey(Key)?.GetValue("IntervalSeconds", 60) ?? 60);
        set { using var k = Registry.CurrentUser.CreateSubKey(Key); k.SetValue("IntervalSeconds", value, RegistryValueKind.DWord); }
    }

    public static (int? Percent, DateTime Time) LastWireless
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            if (k?.GetValue("LastWirelessPercent") is int p && k.GetValue("LastWirelessTime") is string t
                && DateTime.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                return (p, dt);
            return (null, default);
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            k.SetValue("LastWirelessPercent", value.Percent ?? 0, RegistryValueKind.DWord);
            k.SetValue("LastWirelessTime", value.Time.ToString("o"));
        }
    }

    public static bool FirstRunDone
    {
        get => (int)(Registry.CurrentUser.OpenSubKey(Key)?.GetValue("FirstRunDone", 0) ?? 0) == 1;
        set { using var k = Registry.CurrentUser.CreateSubKey(Key); k.SetValue("FirstRunDone", value ? 1 : 0, RegistryValueKind.DWord); }
    }

    public static bool Autostart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(RunName) is string v && v.Contains(Environment.ProcessPath ?? "\0", StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(RunName, false);
        }
    }
}

internal sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray = new();
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly ToolStripMenuItem _statusItem = new("Querying …") { Enabled = false };
    private readonly ToolStripMenuItem _autostartItem = new("Start with Windows");
    private readonly ToolStripMenuItem _intervalMenu = new("Polling interval");
    private readonly SynchronizationContext _ui;
    private int _busy;
    private int _lastWarnLevel = 101;
    private IntPtr _iconHandle;

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    public TrayApp()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        if (!Settings.FirstRunDone)
        {
            Settings.Autostart = true;   // the user wants it to start with Windows
            Settings.FirstRunDone = true;
        }

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        var settingsItem = new ToolStripMenuItem("Mouse settings …", null, (_, _) => OpenSettings());
        settingsItem.Font = new Font(settingsItem.Font, FontStyle.Bold);
        menu.Items.Add(settingsItem);
        menu.Items.Add("Refresh now", null, (_, _) => Refresh());
        foreach (var (label, sec) in new[] { ("30 seconds", 30), ("1 minute", 60), ("5 minutes", 300), ("15 minutes", 900) })
        {
            var it = new ToolStripMenuItem(label) { Tag = sec };
            it.Click += (_, _) => { Settings.IntervalSeconds = sec; ApplyInterval(); };
            _intervalMenu.DropDownItems.Add(it);
        }
        menu.Items.Add(_intervalMenu);
        _autostartItem.Click += (_, _) => { Settings.Autostart = !Settings.Autostart; _autostartItem.Checked = Settings.Autostart; };
        menu.Items.Add(_autostartItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => _autostartItem.Checked = Settings.Autostart;

        _tray.ContextMenuStrip = menu;
        _tray.Text = "XM2w battery: querying …";
        SetIcon("…", Color.Gray, null, false);
        _tray.Visible = true;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowBalloon(); };
        _tray.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };

        _timer.Tick += (_, _) => Refresh();
        ApplyInterval();

        // Re-query when the PC wakes up or USB devices change.
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Resume) Refresh(); };

        Refresh();
    }

    private BatteryStatus? _last;
    private SettingsForm? _settings;

    private void OpenSettings()
    {
        if (_settings is { IsDisposed: false }) { _settings.WindowState = FormWindowState.Normal; _settings.Activate(); return; }
        _settings = new SettingsForm();
        _settings.FormClosed += (_, _) => { _settings = null; Refresh(); };
        _settings.Show();
    }

    private void ApplyInterval()
    {
        int s = Math.Clamp(Settings.IntervalSeconds, 10, 3600);
        _timer.Interval = s * 1000;
        _timer.Start();
        foreach (ToolStripMenuItem it in _intervalMenu.DropDownItems) it.Checked = (int)it.Tag! == s;
    }

    private void Refresh()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        Task.Run(() =>
        {
            BatteryStatus s;
            try { s = Xm2w.Query(); }
            catch (Exception ex) { s = new BatteryStatus(Connection.None, null, false, ex.Message); }
            _ui.Post(_ => { Interlocked.Exchange(ref _busy, 0); Update(s); }, null);
        });
    }

    private static string Describe(BatteryStatus s)
    {
        if (s.Percent is not int p) return s.Error ?? "Unknown";
        if (s.Connection == Connection.Wired)
        {
            if (!s.Charging) return "full (cable)";
            var (lp, lt) = Settings.LastWireless;
            return lp is int w ? $"charging (cable) – last {w} % on {lt:yyyy-MM-dd HH:mm}" : "charging (cable)";
        }
        return $"{p} % (wireless)";
    }

    private void Update(BatteryStatus s)
    {
        _last = s;
        if (s.Connection == Connection.Wireless && s.Percent is int wp) Settings.LastWireless = (wp, DateTime.Now);

        string text = $"XM2w battery: {Describe(s)}\nUpdated: {DateTime.Now:HH:mm}";
        _tray.Text = text.Length > 127 ? text[..127] : text;
        _statusItem.Text = $"Battery: {Describe(s)}";

        if (s.Percent is not int p) SetIcon("?", Color.Gray, null, false);
        else if (s.Connection == Connection.Wired)
            SetIcon(null, Color.FromArgb(80, 180, 255), s.Charging ? Settings.LastWireless.Percent : 100, true);
        else
        {
            Color c = p <= 15 ? Color.FromArgb(255, 70, 60) : p <= 35 ? Color.FromArgb(255, 190, 40) : Color.FromArgb(90, 220, 100);
            SetIcon(p >= 100 ? "100" : p.ToString(), c, p, false);
        }

        if (s.Connection == Connection.Wireless && s.Percent is int q)
        {
            int level = q <= 10 ? 10 : q <= 20 ? 20 : 101;
            if (level < _lastWarnLevel && level <= 20)
                _tray.ShowBalloonTip(5000, "XM2w battery low", $"{q} % left – please charge soon.", ToolTipIcon.Warning);
            _lastWarnLevel = level;
        }
        else if (s.Connection == Connection.Wired) _lastWarnLevel = 101;
    }

    private void ShowBalloon()
    {
        var s = _last;
        _tray.ShowBalloonTip(3000, "Endgame Gear XM2w", s is null ? "Querying …" : $"Battery: {Describe(s)}", ToolTipIcon.None);
        Refresh();
    }

    private void SetIcon(string? txt, Color c, int? bar, bool bolt)
    {
        int size = Math.Max(SystemInformation.SmallIconSize.Width, 16);
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            // Level bar along the bottom.
            float barH = Math.Max(2, size / 8f);
            using (var bg = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillRectangle(bg, 0, size - barH, size, barH);
            if (bar is int pb)
                using (var fb = new SolidBrush(c)) g.FillRectangle(fb, 0, size - barH, size * Math.Clamp(pb, 0, 100) / 100f, barH);

            float area = size - barH;
            using var path = new GraphicsPath();
            if (bolt)
            {
                float u = area / 16f, ox = (size - 10 * u) / 2f;
                path.AddPolygon(new[]
                {
                    new PointF(ox + 6 * u, 0.5f * u), new PointF(ox + 0.5f * u, 9 * u), new PointF(ox + 4.5f * u, 9 * u),
                    new PointF(ox + 3.5f * u, 15.5f * u), new PointF(ox + 9.5f * u, 6.5f * u), new PointF(ox + 5.5f * u, 6.5f * u),
                });
            }
            else
            {
                txt ??= "?";
                float fontPx = txt.Length >= 3 ? size * 0.52f : size * 0.78f;
                using var font = new Font("Segoe UI", fontPx, FontStyle.Bold, GraphicsUnit.Pixel);
                var sz = g.MeasureString(txt, font, PointF.Empty, StringFormat.GenericTypographic);
                path.AddString(txt, font.FontFamily, (int)font.Style, fontPx,
                    new PointF((size - sz.Width) / 2f, (area - sz.Height) / 2f), StringFormat.GenericTypographic);
            }
            using (var outline = new Pen(Color.FromArgb(200, 0, 0, 0), Math.Max(2, size / 10f)) { LineJoin = LineJoin.Round })
                g.DrawPath(outline, path);
            using (var fill = new SolidBrush(c)) g.FillPath(fill, path);
        }

        var h = bmp.GetHicon();
        var old = _tray.Icon;
        _tray.Icon = Icon.FromHandle(h);
        old?.Dispose();
        if (_iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle);
        _iconHandle = h;
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        if (_iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle);
        base.ExitThreadCore();
    }
}
