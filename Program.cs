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
        if (args.Contains("--selftest-profile"))
        {
            var c = MouseConfig.Read();
            if (c is null) { Console.WriteLine("Read failed"); return 1; }
            var orig = c.Original;
            int Diff(byte[] a, byte[] b) => Enumerable.Range(0, 0x70).Count(i => a[i] != b[i]);
            Profiles.Save("_selftest_a", orig);
            var other = MouseConfig.FromBlock(orig);
            other.AngleSnapping = !other.AngleSnapping;
            Profiles.Save("_selftest_b", other.B);
            Console.WriteLine("apply same profile (expect no write): " + (Profiles.Apply("_selftest_a") ?? "OK"));
            Console.WriteLine("apply B: " + (Profiles.Apply("_selftest_b") ?? "OK"));
            var r1 = MouseConfig.Read()!; Console.WriteLine($"  angle snapping now {r1.AngleSnapping}, diff to B: {Diff(r1.B, other.B)}");
            Console.WriteLine("apply A: " + (Profiles.Apply("_selftest_a") ?? "OK"));
            var r2 = MouseConfig.Read()!; Console.WriteLine($"  diff to original: {Diff(r2.B, orig)}");
            Profiles.Delete("_selftest_a"); Profiles.Delete("_selftest_b");
            var u = Updater.CheckAsync().GetAwaiter().GetResult();
            Console.WriteLine($"update check: current {Updater.Current}, newer: {u?.Version.ToString() ?? "none"}");
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--show")
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Form f = args[1] switch { "history" => new HistoryForm(), "poll" => new PollingTestForm(), _ => new OptionsForm() };
            if (args.Length == 3)
                f.Shown += async (_, _) =>
                {
                    await Task.Delay(1500);
                    using var bmp = new Bitmap(f.Width, f.Height);
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    bmp.Save(args[2]);
                    f.Close();
                };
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
        if (args.Length == 2 && args[0] == "--listen")
        {
            Xm2w.Listen(int.Parse(args[1]));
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
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 60_000 };
    private readonly ToolStripMenuItem _statusItem = new("Querying …") { Enabled = false };
    private readonly ToolStripMenuItem _estimateItem = new("") { Enabled = false, Visible = false };
    private readonly ToolStripMenuItem _autostartItem = new("Start with Windows");
    private readonly ToolStripMenuItem _intervalMenu = new("Polling interval");
    private readonly ToolStripMenuItem _profilesMenu = new("Profiles");
    private readonly ToolStripMenuItem _updateItem = new("") { Visible = false };
    private readonly SynchronizationContext _ui;
    private readonly AutoProfileWatcher _auto;
    private readonly CpiWatcher _cpi = new();
    private readonly OsdForm _osd = new();
    private int _busy;
    private int _lastWarnLevel = 101;
    private bool? _wasCharging;
    private IntPtr _iconHandle;
    private UpdateInfo? _update;
    private Action? _balloonClick;
    private DateTime _lastUpdateCheck = DateTime.MinValue;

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
        menu.Items.Add(_estimateItem);
        menu.Items.Add(new ToolStripSeparator());
        var settingsItem = new ToolStripMenuItem("Mouse settings …", null, (_, _) => OpenSettings());
        settingsItem.Font = new Font(settingsItem.Font, FontStyle.Bold);
        menu.Items.Add(settingsItem);
        menu.Items.Add(_profilesMenu);
        menu.Items.Add("Battery history …", null, (_, _) => ShowSingle(ref _history, () => new HistoryForm()));
        menu.Items.Add("Polling rate test …", null, (_, _) => ShowSingle(ref _pollTest, () => new PollingTestForm()));
        menu.Items.Add("Refresh now", null, (_, _) => Refresh());
        foreach (var (label, sec) in new[] { ("30 seconds", 30), ("1 minute", 60), ("5 minutes", 300), ("15 minutes", 900) })
        {
            var it = new ToolStripMenuItem(label) { Tag = sec };
            it.Click += (_, _) => { Settings.IntervalSeconds = sec; ApplyInterval(); };
            _intervalMenu.DropDownItems.Add(it);
        }
        menu.Items.Add(_intervalMenu);
        menu.Items.Add("Options …", null, (_, _) => OpenOptions());
        _updateItem.Click += (_, _) => InstallUpdate();
        _updateItem.Font = new Font(_updateItem.Font, FontStyle.Bold);
        menu.Items.Add(_updateItem);
        _autostartItem.Click += (_, _) => { Settings.Autostart = !Settings.Autostart; _autostartItem.Checked = Settings.Autostart; };
        menu.Items.Add(_autostartItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => { _autostartItem.Checked = Settings.Autostart; BuildProfilesMenu(); };

        _tray.ContextMenuStrip = menu;
        _tray.Text = "XM2w battery: querying …";
        SetIcon("…", Color.Gray, null, false);
        _tray.Visible = true;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowBalloon(); };
        _tray.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };
        _tray.BalloonTipClicked += (_, _) => { var a = _balloonClick; _balloonClick = null; a?.Invoke(); };
        _tray.BalloonTipClosed += (_, _) => _balloonClick = null;

        _timer.Tick += (_, _) => Refresh();
        ApplyInterval();

        // Re-query when the PC wakes up.
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Resume) Refresh(); };

        // CPI display: the mouse reports every CPI button press.
        _osd.CreateControl();
        _ = _osd.Handle;
        _cpi.LevelChanged += level => _ui.Post(_ => ShowCpi(level), null);

        _auto = new AutoProfileWatcher(() => _settings is { IsDisposed: false });
        _auto.Applied += (name, err) =>
        {
            if (err is null) _osd.ShowText(name, "Profile applied");
            BuildProfilesMenu();
        };
        if (AppSettings.AutoProfiles) _auto.Start();

        // Update check: first one a minute after start, then once a day.
        _updateTimer.Tick += async (_, _) => await AutoUpdateCheck();
        _updateTimer.Start();

        Refresh();
        Task.Run(MouseConfig.Read); // fills MouseConfig.LastKnown for the CPI display
    }

    private BatteryStatus? _last;
    private SettingsForm? _settings;
    private HistoryForm? _history;
    private PollingTestForm? _pollTest;
    private OptionsForm? _options;
    private string? _activeProfile;

    private static void ShowSingle<T>(ref T? form, Func<T> create) where T : Form
    {
        if (form is { IsDisposed: false }) { form.WindowState = FormWindowState.Normal; form.Activate(); return; }
        form = create();
        form.Show();
    }

    private void OpenSettings()
    {
        if (_settings is { IsDisposed: false }) { _settings.WindowState = FormWindowState.Normal; _settings.Activate(); return; }
        _settings = new SettingsForm();
        _settings.MouseChanged += () => { _activeProfile = null; _auto.Forget(); };
        _settings.FormClosed += (_, _) => { _settings = null; Refresh(); };
        _settings.Show();
    }

    private void OpenOptions()
    {
        if (_options is { IsDisposed: false }) { _options.Activate(); return; }
        _options = new OptionsForm();
        _options.UpdateFound += u => { if (u is not null) SetUpdate(u); };
        _options.FormClosed += (_, _) =>
        {
            if (_options?.DialogResult == DialogResult.OK)
            {
                if (AppSettings.AutoProfiles) _auto.Start(); else _auto.Stop();
                _lastWarnLevel = 101;
            }
            _options = null;
        };
        _options.Show();
    }

    // ---------- profiles ----------
    private void BuildProfilesMenu()
    {
        _profilesMenu.DropDownItems.Clear();
        var list = Profiles.List();
        foreach (var name in list)
        {
            var it = new ToolStripMenuItem(name) { Checked = name == _activeProfile };
            it.Click += (_, _) => ApplyProfile(name);
            _profilesMenu.DropDownItems.Add(it);
        }
        if (list.Length == 0) _profilesMenu.DropDownItems.Add(new ToolStripMenuItem("(no profiles yet)") { Enabled = false });
        _profilesMenu.DropDownItems.Add(new ToolStripSeparator());
        _profilesMenu.DropDownItems.Add("Save current mouse settings as profile …", null, (_, _) => SaveCurrentAsProfile());
        var auto = new ToolStripMenuItem("Switch automatically per program") { Checked = AppSettings.AutoProfiles };
        auto.Click += (_, _) =>
        {
            AppSettings.AutoProfiles = !AppSettings.AutoProfiles;
            if (AppSettings.AutoProfiles) _auto.Start(); else _auto.Stop();
        };
        _profilesMenu.DropDownItems.Add(auto);
        _profilesMenu.DropDownItems.Add("Manage profiles and rules …", null, (_, _) => OpenOptions());
    }

    private void ApplyProfile(string name)
    {
        _osd.ShowText(name, "Writing profile …");
        Task.Run(() =>
        {
            string? err;
            try { err = Profiles.Apply(name); } catch (Exception ex) { err = ex.Message; }
            _ui.Post(_ =>
            {
                if (err is null) { _activeProfile = name; _osd.ShowText(name, "Profile applied"); }
                else Balloon("Profile not applied", err, ToolTipIcon.Warning);
            }, null);
        });
    }

    private void SaveCurrentAsProfile()
    {
        var name = Prompt.Ask(null, "Save as profile", "Name of the profile (the current settings of the mouse are saved):");
        if (name is null || (name = Profiles.CleanName(name)).Length == 0) return;
        Task.Run(() =>
        {
            var cfg = MouseConfig.Read();
            _ui.Post(_ =>
            {
                if (cfg is null) { Balloon("Profile not saved", "Mouse not reachable.", ToolTipIcon.Warning); return; }
                Profiles.Save(name, cfg.B);
                _activeProfile = name;
                Balloon("Profile saved", $"\"{name}\" contains the current settings of the mouse.", ToolTipIcon.Info);
            }, null);
        });
    }

    // ---------- CPI display ----------
    private void ShowCpi(int level)
    {
        if (!AppSettings.CpiOsd) return;
        var c = MouseConfig.LastKnown;
        if (c is null) { _osd.ShowText($"CPI level {level + 1}", ""); return; }
        int x = c.CpiX(level), y = c.CpiY(level);
        _osd.ShowText(x == y ? $"{x} CPI" : $"{x} / {y} CPI", $"Level {level + 1} of {c.CpiLevelCount}");
    }

    // ---------- updates ----------
    private async Task AutoUpdateCheck()
    {
        _updateTimer.Interval = 60 * 60_000; // look every hour whether a day has passed
        if (!AppSettings.UpdateCheck || DateTime.Now - _lastUpdateCheck < TimeSpan.FromHours(24)) return;
        _lastUpdateCheck = DateTime.Now;
        try
        {
            var u = await Updater.CheckAsync();
            if (u is null || AppSettings.SkippedVersion == u.Tag) return;
            SetUpdate(u);
            Balloon("Update available", $"XM2w Battery Tray {u.Version} is available. Click here to install it.", ToolTipIcon.Info, InstallUpdate);
        }
        catch { /* offline: try again tomorrow */ }
    }

    private void SetUpdate(UpdateInfo u)
    {
        _update = u;
        _updateItem.Text = $"Install update {u.Version} …";
        _updateItem.Visible = true;
    }

    private async void InstallUpdate()
    {
        if (_update is not { } u) return;
        var r = MessageBox.Show($"Install XM2w Battery Tray {u.Version}?\n\nThe app downloads the new version from GitHub, closes and starts again.\n" +
                                "Yes = install, No = open the release page, Cancel = skip this version.",
            "XM2w Battery Tray", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.No) { Updater.OpenPage(u.PageUrl); return; }
        if (r == DialogResult.Cancel) { AppSettings.SkippedVersion = u.Tag; _updateItem.Visible = false; return; }
        try
        {
            _updateItem.Enabled = false;
            _updateItem.Text = "Downloading update …";
            await Updater.InstallAsync(u);
            ExitThread();
        }
        catch (Exception ex)
        {
            _updateItem.Enabled = true;
            _updateItem.Text = $"Install update {u.Version} …";
            MessageBox.Show("The update failed: " + ex.Message + "\n\nYou can download it from the release page instead.", "XM2w Battery Tray",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Updater.OpenPage(u.PageUrl);
        }
    }

    // ---------- battery ----------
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

    private static string? EstimateText()
    {
        var e = BatteryHistory.Estimate();
        return e is { } x ? $"Lasts {BatteryHistory.FormatDuration(x.RemainingHours)} ({x.PerHour * 24:0.#} %/day)" : null;
    }

    private void Update(BatteryStatus s)
    {
        _last = s;
        if (s.Connection == Connection.Wireless && s.Percent is int wp) Settings.LastWireless = (wp, DateTime.Now);
        BatteryHistory.Add(s);

        string? est = s.Connection == Connection.Wireless ? EstimateText() : null;
        string text = $"XM2w battery: {Describe(s)}" + (est is null ? "" : $"\n{est}") + $"\nUpdated: {DateTime.Now:HH:mm}";
        _tray.Text = text.Length > 127 ? text[..127] : text;
        _statusItem.Text = $"Battery: {Describe(s)}";
        _estimateItem.Text = est ?? "";
        _estimateItem.Visible = est is not null;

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
            int hi = AppSettings.WarnHigh, lo = AppSettings.WarnLow;
            int level = q <= lo ? lo : q <= hi ? hi : 101;
            if (level < _lastWarnLevel && level <= hi)
                Balloon("XM2w battery low", $"{q} % left – please charge soon.", ToolTipIcon.Warning);
            _lastWarnLevel = level;
        }
        else if (s.Connection == Connection.Wired) _lastWarnLevel = 101;

        // fully charged: was charging on the cable, now full
        if (s.Connection == Connection.Wired && s.Percent is not null)
        {
            if (_wasCharging == true && !s.Charging && AppSettings.NotifyFull)
                Balloon("XM2w fully charged", "You can unplug the cable.", ToolTipIcon.Info);
            _wasCharging = s.Charging;
        }
        else if (s.Connection == Connection.Wireless) _wasCharging = null;
    }

    private void Balloon(string title, string text, ToolTipIcon icon, Action? onClick = null)
    {
        _balloonClick = onClick;
        _tray.ShowBalloonTip(5000, title, text, icon);
    }

    private void ShowBalloon()
    {
        var s = _last;
        string? est = s?.Connection == Connection.Wireless ? EstimateText() : null;
        Balloon("Endgame Gear XM2w", s is null ? "Querying …" : $"Battery: {Describe(s)}" + (est is null ? "" : $"\n{est}"), ToolTipIcon.None);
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
        _updateTimer.Stop();
        _auto.Dispose();
        _cpi.Dispose();
        _osd.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        if (_iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle);
        base.ExitThreadCore();
    }
}
