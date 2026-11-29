using G = XM2wBattery.MouseConfig.Group;

namespace XM2wBattery;

internal sealed class SettingsForm : Form
{
    public bool SkipAutoLoad { get; init; }
    private MouseConfig? _cfg;
    private bool _loading;
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(4, 8, 4, 0) };
    private readonly Button _apply = new() { Text = "Apply", AutoSize = true, Enabled = false };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };

    // Basis
    private readonly NumericUpDown _levelCount = Num(1, 4);
    private readonly RadioButton[] _active = new RadioButton[4];
    private readonly NumericUpDown[] _cpiX = new NumericUpDown[4], _cpiY = new NumericUpDown[4];
    private readonly CheckBox _xySep = new() { Text = "Set X and Y separately", AutoSize = true };
    private readonly ComboBox _lod = Combo();
    private readonly CheckBox _angleSnap = Check("Angle Snapping");
    private readonly CheckBox _ripple = Check("Ripple Control");
    private readonly CheckBox _ledLift = Check("Turn LED off on lift-off");

    // Erweitert
    private readonly ComboBox _polling = Combo();
    private readonly CheckBox _motionSync = Check("Motion Sync");
    private readonly CheckBox _slam = Check("Slamclick filter");
    private readonly CheckBox _glass = Check("Glass mode (sensor)");
    private readonly CheckBox _maxFps = Check("Force maximum sensor FPS");
    private readonly NumericUpDown _angleTune = Num(-127, 127);
    private readonly CheckBox _mcUnlock = Check("Unlock multiclick filter");
    private readonly NumericUpDown[] _filter = new NumericUpDown[5];
    private readonly ComboBox _spdtL = Combo(), _spdtR = Combo();
    private static readonly G[] FilterGroups = { G.Left, G.Right, G.Middle, G.Forward, G.Back };

    // Tasten
    private static readonly (G g, string name)[] Remappable =
        { (G.Right, "Right button"), (G.Middle, "Middle button"), (G.Forward, "Forward button"), (G.Back, "Back button"), (G.WheelUp, "Wheel up"), (G.WheelDown, "Wheel down") };
    private readonly ComboBox[] _btn = new ComboBox[6];

    // Energie
    private readonly CheckBox _psOn = Check("Power saving after");
    private readonly NumericUpDown _psMin = Num(1, 120);
    private readonly CheckBox _dsOn = Check("Deep sleep after");
    private readonly NumericUpDown _dsMin = Num(1, 120);

    public SettingsForm()
    {
        Text = "XM2w Battery Tray – Mouse settings";
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(800, 680);
        MinimumSize = new Size(760, 600);
        StartPosition = FormStartPosition.CenterScreen;

        _tabs.TabPages.Add(BuildBasic());
        _tabs.TabPages.Add(BuildAdvanced());
        _tabs.TabPages.Add(BuildButtons());
        _tabs.TabPages.Add(BuildPower());

        var reload = new Button { Text = "Reload", AutoSize = true };
        reload.Click += async (_, _) => await LoadAsync();
        var backup = new Button { Text = "Back up …", AutoSize = true };
        backup.Click += (_, _) => SaveBackupAs();
        var restore = new Button { Text = "Restore …", AutoSize = true };
        restore.Click += async (_, _) => await RestoreAsync();
        var saveProfile = new Button { Text = "Save as profile …", AutoSize = true };
        saveProfile.Click += (_, _) => SaveProfile();
        var reset = new Button { Text = "Factory reset", AutoSize = true };
        reset.Click += async (_, _) => await FactoryResetAsync();
        _apply.Click += async (_, _) => await ApplyAsync();

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6), FlowDirection = FlowDirection.LeftToRight };
        bar.Controls.AddRange(new Control[] { _apply, reload, saveProfile, backup, restore, reset });
        _status.Dock = DockStyle.Bottom; _status.AutoSize = false; _status.Height = 30; _status.Padding = new Padding(10, 6, 4, 0);
        Controls.Add(_tabs);
        Controls.Add(bar);
        Controls.Add(_status);

        HookChanges(this);
        Shown += async (_, _) => { if (!SkipAutoLoad) await LoadAsync(); };
    }

    /// <summary>Diagnostics: render every tab to PNG files.</summary>
    public async Task SnapshotAsync(string dir)
    {
        await LoadAsync();
        for (int i = 0; i < _tabs.TabPages.Count; i++)
        {
            _tabs.SelectedIndex = i;
            Application.DoEvents();
            using var bmp = new Bitmap(Width, Height);
            DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
            bmp.Save(Path.Combine(dir, $"tab{i}.png"));
        }
    }

    // ---------- UI helpers ----------
    private static NumericUpDown Num(int min, int max) => new() { Minimum = min, Maximum = max, Width = 80 };
    private static ComboBox Combo() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private static CheckBox Check(string t) => new() { Text = t, AutoSize = true };

    private static TableLayoutPanel Grid(int cols)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = cols, Padding = new Padding(10) };
        for (int i = 0; i < cols; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return t;
    }
    private static Label L(string t) => new() { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 8, 0) };
    private static void Row(TableLayoutPanel t, params Control?[] cells)
    {
        int r = t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        for (int i = 0; i < cells.Length; i++)
            if (cells[i] is Control c) t.Controls.Add(c, i, r);
    }
    private static void Span(TableLayoutPanel t, Control c)
    {
        if (c is Label or CheckBox) c.MaximumSize = new Size(440, 0);
        int r = t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(c, 0, r);
        t.SetColumnSpan(c, t.ColumnCount);
    }

    private TabPage BuildBasic()
    {
        var t = Grid(4);
        Row(t, L("Number of CPI levels"), _levelCount);
        Row(t, L(""), L("Active"), L("CPI X"), L("CPI Y"));
        for (int i = 0; i < 4; i++)
        {
            _active[i] = new RadioButton { Text = $"Level {i + 1}", AutoSize = true };
            _cpiX[i] = new NumericUpDown { Minimum = 10, Maximum = 30000, Increment = 50, Width = 90 };
            _cpiY[i] = new NumericUpDown { Minimum = 10, Maximum = 30000, Increment = 50, Width = 90 };
            int k = i;
            _cpiX[i].ValueChanged += (_, _) => { if (!_xySep.Checked && !_loading) _cpiY[k].Value = _cpiX[k].Value; };
            Row(t, L(""), _active[i], _cpiX[i], _cpiY[i]);
        }
        _xySep.CheckedChanged += (_, _) => { foreach (var y in _cpiY) y.Enabled = _xySep.Checked; };
        Row(t, L(""), _xySep);
        Span(t, L("CPI: 10–30000, in steps of 10 up to 10000 and steps of 50 above."));
        Row(t, L("Lift-off distance"), _lod);
        Row(t, L(""), _angleSnap);
        Row(t, L(""), _ripple);
        Row(t, L(""), _ledLift);
        var p = new TabPage("Basic"); p.AutoScroll = true; p.Controls.Add(t); return p;
    }

    private TabPage BuildAdvanced()
    {
        var t = Grid(3);
        foreach (var (_, n) in MouseConfig.PollingRates) _polling.Items.Add(n);
        Row(t, L("Polling rate"), _polling);
        Row(t, L(""), _motionSync);
        Row(t, L(""), _slam);
        Row(t, L(""), _glass);
        Row(t, L(""), _maxFps);
        Row(t, L("Sensor angle"), _angleTune, L("−127 … +127"));
        Span(t, _mcUnlock);
        Span(t, L("Note: this is not classic debounce – lower values do not reduce click latency."));
        string[] names = { "left", "right", "middle", "forward", "back" };
        foreach (var c in new[] { _spdtL, _spdtR }) c.Items.AddRange(new object[] { "Off", "GX Speed Mode", "GX Safe Mode" });
        for (int i = 0; i < 5; i++)
        {
            _filter[i] = Num(0, 25);
            Row(t, L($"Multiclick filter {names[i]}"), _filter[i], L("0 … 25 (default 8)"));
        }
        Row(t, L("SPDT left"), _spdtL);
        Row(t, L("SPDT right"), _spdtR);
        _glass.CheckedChanged += (_, _) => { if (!_loading) OnGlassChanged(); };
        _mcUnlock.CheckedChanged += (_, _) => UpdateEnables();
        _spdtL.SelectedIndexChanged += (_, _) => UpdateEnables();
        _spdtR.SelectedIndexChanged += (_, _) => UpdateEnables();
        _polling.SelectedIndexChanged += (_, _) => UpdateEnables();
        var p = new TabPage("Advanced"); p.AutoScroll = true; p.Controls.Add(t); return p;
    }

    private TabPage BuildButtons()
    {
        var t = Grid(2);
        Span(t, L("The left button and the CPI button cannot be remapped (same as in the official tool)."));
        for (int i = 0; i < Remappable.Length; i++)
        {
            _btn[i] = Combo();
            Row(t, L(Remappable[i].name), _btn[i]);
        }
        var p = new TabPage("Buttons"); p.AutoScroll = true; p.Controls.Add(t); return p;
    }

    private TabPage BuildPower()
    {
        var t = Grid(3);
        Row(t, _psOn, _psMin, L("minutes"));
        Row(t, _dsOn, _dsMin, L("minutes"));
        Span(t, L("With “1000 Hz (power saving)” and “125 Hz” power saving is always on."));
        _psOn.CheckedChanged += (_, _) => UpdateEnables();
        _dsOn.CheckedChanged += (_, _) => UpdateEnables();
        var p = new TabPage("Power"); p.AutoScroll = true; p.Controls.Add(t); return p;
    }

    private void HookChanges(Control root)
    {
        foreach (Control c in root.Controls)
        {
            switch (c)
            {
                case CheckBox cb: cb.CheckedChanged += (_, _) => MarkDirty(); break;
                case RadioButton rb: rb.CheckedChanged += (_, _) => MarkDirty(); break;
                case NumericUpDown n: n.ValueChanged += (_, _) => MarkDirty(); break;
                case ComboBox co: co.SelectedIndexChanged += (_, _) => MarkDirty(); break;
            }
            HookChanges(c);
        }
    }
    private void MarkDirty() { if (!_loading && _cfg is not null) _apply.Enabled = true; }

    private void FillLod(bool glass, byte raw)
    {
        _lod.Items.Clear();
        _lod.Items.AddRange(glass ? MouseConfig.LodGlass : MouseConfig.LodNormal);
        int idx = glass ? raw - 1 : raw;
        _lod.SelectedIndex = Math.Clamp(idx, 0, _lod.Items.Count - 1);
    }

    private void OnGlassChanged()
    {
        if (_cfg is null) return;
        _cfg.LodRaw = LodRawFromUi(!_glass.Checked);
        _cfg.GlassMode = _glass.Checked; // converts the LOD value like the official tool
        bool l = _loading; _loading = true;
        FillLod(_glass.Checked, _cfg.LodRaw);
        _loading = l;
    }
    private byte LodRawFromUi(bool glass) => (byte)(glass ? _lod.SelectedIndex + 1 : _lod.SelectedIndex);

    private void UpdateEnables()
    {
        for (int i = 0; i < 5; i++) _filter[i].Enabled = _mcUnlock.Checked;
        _spdtL.Enabled = _spdtR.Enabled = _mcUnlock.Checked;
        if (_spdtL.SelectedIndex > 0) _filter[0].Enabled = false;
        if (_spdtR.SelectedIndex > 0) _filter[1].Enabled = false;
        bool forcedPs = _polling.SelectedIndex is 3 or 4;
        if (forcedPs && !_psOn.Checked) _psOn.Checked = true;
        _psOn.Enabled = !forcedPs;
        _psMin.Enabled = _psOn.Checked;
        _dsMin.Enabled = _dsOn.Checked;
    }

    // ---------- load / save ----------
    private void SetBusy(bool busy, string text)
    {
        _status.Text = text;
        _tabs.Enabled = !busy;
        UseWaitCursor = busy;
        if (busy) _apply.Enabled = false;
    }

    private async Task LoadAsync()
    {
        SetBusy(true, "Reading settings …");
        var cfg = await Task.Run(MouseConfig.Read);
        bool wired = await Task.Run(Xm2w.IsWired);
        if (cfg is null)
        {
            SetBusy(false, "Mouse not reachable.");
            _tabs.Enabled = false;
            return;
        }
        _cfg = cfg;
        ToUi(cfg);
        SetBusy(false, wired ? "Connected via cable." : "Connected wirelessly.");
        _polling.Enabled = !wired;
        if (wired) _status.Text += " Polling rate is fixed at 1000 Hz on cable.";
    }

    private void ToUi(MouseConfig c)
    {
        _loading = true;
        _levelCount.Value = c.CpiLevelCount;
        bool sep = false;
        for (int i = 0; i < 4; i++)
        {
            _cpiX[i].Value = Math.Clamp(c.CpiX(i), 10, 30000);
            _cpiY[i].Value = Math.Clamp(c.CpiY(i), 10, 30000);
            sep |= c.CpiX(i) != c.CpiY(i);
        }
        _active[c.ActiveCpiLevel].Checked = true;
        _xySep.Checked = sep;
        foreach (var y in _cpiY) y.Enabled = sep;
        _glass.Checked = c.GlassMode;
        FillLod(c.GlassMode, c.LodRaw);
        _angleSnap.Checked = c.AngleSnapping;
        _ripple.Checked = c.RippleControl;
        _ledLift.Checked = c.LedOffOnLiftOff;

        int pi = Array.FindIndex(MouseConfig.PollingRates, r => r.Code == c.PollingCode);
        if (pi < 0)
        {
            _polling.Items.Add($"Unknown (0x{c.PollingCode:X2})");
            pi = _polling.Items.Count - 1;
        }
        _polling.SelectedIndex = pi;
        _motionSync.Checked = c.MotionSync;
        _slam.Checked = c.SlamclickFilter;
        _maxFps.Checked = c.ForceMaxFps;
        _angleTune.Value = c.AngleTuning;
        _mcUnlock.Checked = c.MulticlickUnlocked;
        for (int i = 0; i < 5; i++) _filter[i].Value = c.GetFilter(FilterGroups[i]);
        _spdtL.SelectedIndex = c.GetSpdt(G.Left);
        _spdtR.SelectedIndex = c.GetSpdt(G.Right);

        for (int i = 0; i < Remappable.Length; i++)
        {
            var cb = _btn[i];
            cb.Items.Clear();
            foreach (var a in MouseConfig.Actions) cb.Items.Add(a.Name);
            int a2 = c.GetAction(Remappable[i].g);
            if (a2 < 0) { cb.Items.Add($"{c.DescribeRaw(Remappable[i].g)} – unchanged"); a2 = cb.Items.Count - 1; }
            cb.SelectedIndex = a2;
        }

        _psOn.Checked = c.PowerSavingOn; _psMin.Value = c.PowerSavingMinutes;
        _dsOn.Checked = c.DeepSleepOn; _dsMin.Value = c.DeepSleepMinutes;
        _loading = false;
        UpdateEnables();
        _apply.Enabled = false;
    }

    private void FromUi(MouseConfig c)
    {
        c.CpiLevelCount = (int)_levelCount.Value;
        for (int i = 0; i < 4; i++)
        {
            int x = (int)_cpiX[i].Value;
            c.SetCpi(i, x, _xySep.Checked ? (int)_cpiY[i].Value : x);
            if (_active[i].Checked) c.ActiveCpiLevel = i;
        }
        if (c.ActiveCpiLevel >= c.CpiLevelCount) c.ActiveCpiLevel = c.CpiLevelCount - 1;
        c.GlassMode = _glass.Checked;
        c.LodRaw = LodRawFromUi(_glass.Checked);
        c.AngleSnapping = _angleSnap.Checked;
        c.RippleControl = _ripple.Checked;
        c.LedOffOnLiftOff = _ledLift.Checked;

        if (_polling.Enabled && _polling.SelectedIndex < MouseConfig.PollingRates.Length)
            c.PollingCode = MouseConfig.PollingRates[_polling.SelectedIndex].Code;
        c.MotionSync = _motionSync.Checked;
        c.SlamclickFilter = _slam.Checked;
        c.ForceMaxFps = _maxFps.Checked;
        c.AngleTuning = (sbyte)_angleTune.Value;

        c.MulticlickUnlocked = _mcUnlock.Checked;
        if (_mcUnlock.Checked)
        {
            for (int i = 0; i < 5; i++) c.SetFilter(FilterGroups[i], (int)_filter[i].Value);
            c.SetSpdt(G.Left, _spdtL.SelectedIndex, (int)_filter[0].Value);
            c.SetSpdt(G.Right, _spdtR.SelectedIndex, (int)_filter[1].Value);
        }
        else
        {
            // like the official tool: locking the filter resets it to 8 and SPDT off
            foreach (var g in FilterGroups) c.SetFilter(g, 8);
        }

        for (int i = 0; i < Remappable.Length; i++)
            if (_btn[i].SelectedIndex < MouseConfig.Actions.Length)
                c.SetAction(Remappable[i].g, _btn[i].SelectedIndex);

        c.PowerSavingOn = _psOn.Checked; c.PowerSavingMinutes = (int)_psMin.Value;
        c.DeepSleepOn = _dsOn.Checked; c.DeepSleepMinutes = (int)_dsMin.Value;
    }

    private static string BackupDir
    {
        get { var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XM2wBattery", "Backups"); Directory.CreateDirectory(d); return d; }
    }

    private async Task ApplyAsync()
    {
        if (_cfg is null) return;
        FromUi(_cfg);
        if (!_cfg.IsDirty) { _apply.Enabled = false; _status.Text = "No changes."; return; }
        File.WriteAllBytes(Path.Combine(BackupDir, $"before-change-{DateTime.Now:yyyyMMdd-HHmmss}.bin"), _cfg.Original);
        SetBusy(true, "Writing settings …");
        var cfg = _cfg;
        string? err = await Task.Run(() => cfg.Apply());
        if (err is not null) { SetBusy(false, "Error: " + err); _apply.Enabled = true; return; }

        // verify by reading back
        var check = await Task.Run(MouseConfig.Read);
        if (check is null) { SetBusy(false, "Written, but verification failed (mouse not reachable)."); return; }
        var diffs = Enumerable.Range(0, 0x70).Where(i => check.B[i] != cfg.B[i] && i != 0x05).ToList();
        _cfg = check;
        ToUi(check);
        MouseChanged?.Invoke();
        SetBusy(false, diffs.Count == 0 ? $"Saved ({DateTime.Now:HH:mm:ss})." : $"Saved, but {diffs.Count} byte(s) differ – please check.");
    }

    /// <summary>Raised after the user wrote settings by hand (so automatic profiles re-apply on the next match).</summary>
    public event Action? MouseChanged;

    private void SaveProfile()
    {
        if (_cfg is null) return;
        var name = Prompt.Ask(this, "Save as profile", "Name of the profile (the values shown in this window are saved):");
        if (name is null) return;
        name = Profiles.CleanName(name);
        if (name.Length == 0) return;
        if (Profiles.List().Contains(name, StringComparer.OrdinalIgnoreCase)
            && MessageBox.Show(this, $"Replace profile \"{name}\"?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        bool dirty = _apply.Enabled;
        var copy = MouseConfig.FromBlock(_cfg.B);
        FromUi(copy);
        Profiles.Save(name, copy.B);
        _status.Text = $"Profile \"{name}\" saved." + (dirty ? " The changes are not written to the mouse yet – press Apply for that." : "");
    }

    private void SaveBackupAs()
    {
        if (_cfg is null) return;
        using var d = new SaveFileDialog { Filter = "XM2w backup (*.bin)|*.bin", FileName = $"xm2w-{DateTime.Now:yyyyMMdd}.bin", InitialDirectory = BackupDir };
        if (d.ShowDialog(this) == DialogResult.OK) { File.WriteAllBytes(d.FileName, _cfg.Original); _status.Text = "Backup saved."; }
    }

    private async Task RestoreAsync()
    {
        using var d = new OpenFileDialog { Filter = "XM2w backup (*.bin)|*.bin", InitialDirectory = BackupDir };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var bytes = File.ReadAllBytes(d.FileName);
        if (MessageBox.Show(this, "Write all settings from this backup to the mouse?", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        SetBusy(true, "Restoring …");
        string? err = await Task.Run(() => MouseConfig.RestoreBlock(bytes));
        SetBusy(false, err ?? "Restored.");
        await LoadAsync();
    }

    private async Task FactoryResetAsync()
    {
        if (MessageBox.Show(this, "Really reset the mouse to factory settings?\nYour current settings will be backed up first.", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (_cfg is not null) File.WriteAllBytes(Path.Combine(BackupDir, $"before-reset-{DateTime.Now:yyyyMMdd-HHmmss}.bin"), _cfg.Original);
        SetBusy(true, "Resetting …");
        bool ok = await Task.Run(MouseConfig.FactoryReset);
        await Task.Delay(500);
        SetBusy(false, ok ? "Reset done." : "Reset was not confirmed.");
        await LoadAsync();
    }
}
