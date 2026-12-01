using System.Diagnostics;

namespace XM2wBattery;

/// <summary>App options: notifications, CPI display, updates, profiles and automatic profile rules.</summary>
internal sealed class OptionsForm : Form
{
    private readonly NumericUpDown _warnHigh = new() { Minimum = 0, Maximum = 100, Width = 60 };
    private readonly NumericUpDown _warnLow = new() { Minimum = 0, Maximum = 100, Width = 60 };
    private readonly CheckBox _full = new() { Text = "Notify when the mouse is fully charged on the cable", AutoSize = true };
    private readonly CheckBox _osd = new() { Text = "Show the CPI value on screen when the CPI button is pressed", AutoSize = true };
    private readonly CheckBox _upd = new() { Text = "Check GitHub for new versions once a day", AutoSize = true };
    private readonly Label _updState = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

    private readonly ListBox _profiles = new() { Width = 220, Height = 120, IntegralHeight = false };
    private readonly CheckBox _auto = new() { Text = "Switch profiles automatically by the program in the foreground", AutoSize = true };
    private readonly ComboBox _default = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly DataGridView _rules = new()
    {
        Width = 560, Height = 170, AllowUserToAddRows = false, RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle,
    };
    private readonly ComboBox _running = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 220 };
    private readonly DataGridViewComboBoxColumn _profileCol = new() { HeaderText = "Profile", FlatStyle = FlatStyle.Flat };

    public OptionsForm()
    {
        Text = "XM2w Companion – Options";
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 720);
        MinimumSize = new Size(600, 500);
        StartPosition = FormStartPosition.CenterScreen;

        var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(12) };
        void Add(Control c) { t.RowCount++; t.RowStyles.Add(new RowStyle(SizeType.AutoSize)); t.Controls.Add(c, 0, t.RowCount - 1); }
        Label H(string s) => new() { Text = s, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(0, 10, 0, 4) };
        FlowLayoutPanel Flow(params Control[] cs) { var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) }; f.Controls.AddRange(cs); return f; }
        Label L(string s) => new() { Text = s, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

        Add(H("Battery"));
        Add(Flow(L("Warn at"), _warnHigh, L("% and again at"), _warnLow, L("%")));
        Add(_full);

        Add(H("CPI display"));
        Add(_osd);
        Add(L("Not visible over games in exclusive fullscreen."));

        Add(H("Updates"));
        var checkNow = new Button { Text = "Check now", AutoSize = true };
        checkNow.Click += async (_, _) => await CheckNow();
        Add(_upd);
        Add(Flow(checkNow, _updState));
        _updState.Text = $"Installed: {Updater.Current}";

        Add(H("Profiles"));
        var del = new Button { Text = "Delete", AutoSize = true };
        del.Click += (_, _) => DeleteProfile();
        var open = new Button { Text = "Open folder", AutoSize = true };
        open.Click += (_, _) => Process.Start(new ProcessStartInfo(Profiles.Dir) { UseShellExecute = true });
        var pbtn = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(0) };
        pbtn.Controls.AddRange(new Control[] { del, open });
        Add(Flow(_profiles, pbtn));
        Add(new Label { Text = "Create profiles in the settings window (\"Save as profile …\") or in the tray menu.", AutoSize = true, MaximumSize = new Size(560, 0) });

        Add(H("Automatic profiles"));
        Add(_auto);
        Add(Flow(L("Otherwise use"), _default));
        _rules.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Program (exe)", FillWeight = 55 });
        _profileCol.FillWeight = 45;
        _rules.Columns.Add(_profileCol);
        _rules.DataError += (_, e) => e.ThrowException = false;
        Add(_rules);
        var addRule = new Button { Text = "Add", AutoSize = true };
        addRule.Click += (_, _) => AddRule(_running.Text);
        var removeRule = new Button { Text = "Remove selected", AutoSize = true };
        removeRule.Click += (_, _) => { foreach (DataGridViewRow r in _rules.SelectedRows) _rules.Rows.Remove(r); };
        Add(Flow(L("Program:"), _running, addRule, removeRule));
        Add(new Label { Text = "Pick a running program or type its exe name, e.g. cs2.exe. While the settings window is open nothing is switched.", AutoSize = true, MaximumSize = new Size(560, 0) });

        // The window is shown modeless (Show), so a button's DialogResult would not close it: close it here.
        var ok = new Button { Text = "OK", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true };
        ok.Click += (_, _) => { SaveAndClose(); DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        bar.Controls.AddRange(new Control[] { cancel, ok });
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(t);
        Controls.Add(scroll);
        Controls.Add(bar);
        AcceptButton = ok; CancelButton = cancel;

        LoadValues();
    }

    private void LoadValues()
    {
        _warnHigh.Value = AppSettings.WarnHigh;
        _warnLow.Value = AppSettings.WarnLow;
        _full.Checked = AppSettings.NotifyFull;
        _osd.Checked = AppSettings.CpiOsd;
        _upd.Checked = AppSettings.UpdateCheck;
        _auto.Checked = AppSettings.AutoProfiles;
        FillProfiles();
        foreach (var (exe, prof) in AppSettings.Rules)
        {
            if (!_profileCol.Items.Contains(prof)) _profileCol.Items.Add(prof);
            _rules.Rows.Add(exe, prof);
        }
        var names = Process.GetProcesses()
            .Where(p => { try { return p.MainWindowHandle != IntPtr.Zero; } catch { return false; } })
            .Select(p => p.ProcessName + ".exe").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToArray();
        _running.Items.AddRange(names);
    }

    private void FillProfiles()
    {
        var list = Profiles.List();
        _profiles.Items.Clear(); _profiles.Items.AddRange(list);
        _default.Items.Clear(); _default.Items.Add("(leave the mouse as it is)"); _default.Items.AddRange(list);
        int i = Array.IndexOf(list, AppSettings.DefaultProfile);
        _default.SelectedIndex = i < 0 ? 0 : i + 1;
        foreach (var n in list) if (!_profileCol.Items.Contains(n)) _profileCol.Items.Add(n);
    }

    private void AddRule(string exe)
    {
        exe = exe.Trim();
        if (exe.Length == 0) return;
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
        var list = Profiles.List();
        if (list.Length == 0) { MessageBox.Show(this, "Create a profile first.", Text); return; }
        _rules.Rows.Add(exe, list[0]);
    }

    private void DeleteProfile()
    {
        if (_profiles.SelectedItem is not string n) return;
        if (MessageBox.Show(this, $"Delete profile \"{n}\"?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Profiles.Delete(n);
        FillProfiles();
    }

    private async Task CheckNow()
    {
        _updState.Text = "Checking …";
        try
        {
            var u = await Updater.CheckAsync();
            _updState.Text = u is null ? $"Version {Updater.Current} is up to date." : $"Version {u.Version} is available – use the tray menu to install it.";
            if (u is not null) AppSettings.SkippedVersion = "";
            UpdateFound?.Invoke(u);
        }
        catch (Exception ex) { _updState.Text = "Check failed: " + ex.Message; }
    }

    /// <summary>Raised when "Check now" found a newer version.</summary>
    public event Action<UpdateInfo?>? UpdateFound;

    private void SaveAndClose()
    {
        _rules.EndEdit();
        AppSettings.WarnHigh = (int)Math.Max(_warnHigh.Value, _warnLow.Value);
        AppSettings.WarnLow = (int)Math.Min(_warnHigh.Value, _warnLow.Value);
        AppSettings.NotifyFull = _full.Checked;
        AppSettings.CpiOsd = _osd.Checked;
        AppSettings.UpdateCheck = _upd.Checked;
        AppSettings.AutoProfiles = _auto.Checked;
        AppSettings.DefaultProfile = _default.SelectedIndex > 0 ? (string)_default.SelectedItem! : "";
        var rules = new List<(string, string)>();
        foreach (DataGridViewRow r in _rules.Rows)
            if (r.Cells[0].Value is string e && r.Cells[1].Value is string p && e.Trim().Length > 0)
                rules.Add((e.Trim(), p));
        AppSettings.Rules = rules;
    }
}

/// <summary>Minimal text prompt.</summary>
internal static class Prompt
{
    public static string? Ask(IWin32Window? owner, string title, string question, string initial = "")
    {
        using var f = new Form
        {
            Text = title, Font = new Font("Segoe UI", 9f), AutoScaleMode = AutoScaleMode.Dpi, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(380, 130), ShowInTaskbar = owner is null,
        };
        var l = new Label { Text = question, Left = 12, Top = 12, AutoSize = true };
        var tb = new TextBox { Text = initial, Left = 12, Top = 40, Width = 356 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 200, Top = 86, Width = 80 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 288, Top = 86, Width = 80 };
        f.Controls.AddRange(new Control[] { l, tb, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        f.TopMost = owner is null;
        return f.ShowDialog(owner) == DialogResult.OK && tb.Text.Trim().Length > 0 ? tb.Text.Trim() : null;
    }
}
