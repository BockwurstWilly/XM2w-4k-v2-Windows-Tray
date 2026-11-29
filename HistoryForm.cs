using System.Drawing.Drawing2D;

namespace XM2wBattery;

/// <summary>Battery history chart with runtime estimate.</summary>
internal sealed class HistoryForm : Form
{
    private readonly ComboBox _range = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    private readonly Label _info = new() { AutoSize = true, Padding = new Padding(10, 8, 0, 0) };
    private readonly Panel _chart = new DoubleBufferedPanel { Dock = DockStyle.Fill, BackColor = Color.White };
    private static readonly (string Name, int Days)[] Ranges = { ("24 hours", 1), ("7 days", 7), ("30 days", 30), ("90 days", 90) };

    private sealed class DoubleBufferedPanel : Panel { public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; } }

    public HistoryForm()
    {
        Text = "XM2w Battery Tray – Battery history";
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 440);
        MinimumSize = new Size(500, 300);
        StartPosition = FormStartPosition.CenterScreen;

        foreach (var r in Ranges) _range.Items.Add(r.Name);
        _range.SelectedIndex = 1;
        _range.SelectedIndexChanged += (_, _) => _chart.Invalidate();

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        top.Controls.Add(new Label { Text = "Show:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        top.Controls.Add(_range);
        top.Controls.Add(_info);
        _chart.Paint += PaintChart;
        Controls.Add(_chart);
        Controls.Add(top);
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        var e = BatteryHistory.Estimate();
        _info.Text = e is { } x
            ? $"Current: {x.CurrentPercent} %   ·   Drain since last charge: {x.PerHour * 24:0.#} % per day   ·   Remaining: {BatteryHistory.FormatDuration(x.RemainingHours)}"
            : "Not enough data for an estimate yet (needs at least 1 hour and 3 % drop since the last charge).";
    }

    private void PaintChart(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int days = Ranges[Math.Max(0, _range.SelectedIndex)].Days;
        var to = DateTime.Now; var from = to.AddDays(-days);
        var rc = new Rectangle(50, 16, _chart.ClientSize.Width - 70, _chart.ClientSize.Height - 50);
        if (rc.Width < 50 || rc.Height < 50) return;

        float X(DateTime t) => rc.Left + (float)((t - from).TotalSeconds / (to - from).TotalSeconds) * rc.Width;
        float Y(int p) => rc.Bottom - p / 100f * rc.Height;

        using var grid = new Pen(Color.FromArgb(225, 225, 230));
        using var axisBrush = new SolidBrush(Color.FromArgb(110, 110, 120));
        using var small = new Font("Segoe UI", 8f);
        for (int p = 0; p <= 100; p += 20)
        {
            g.DrawLine(grid, rc.Left, Y(p), rc.Right, Y(p));
            g.DrawString($"{p} %", small, axisBrush, 6, Y(p) - 7);
        }
        int steps = days == 1 ? 6 : Math.Min(days, 10);
        for (int i = 0; i <= steps; i++)
        {
            var t = from.AddTicks((to - from).Ticks * i / steps);
            float x = X(t);
            g.DrawLine(grid, x, rc.Top, x, rc.Bottom);
            var lbl = days == 1 ? t.ToString("HH:mm") : t.ToString("MM-dd");
            g.DrawString(lbl, small, axisBrush, x - 14, rc.Bottom + 4);
        }

        var s = BatteryHistory.Samples.Where(x => x.Time >= from.AddHours(-12)).ToList();
        if (s.Count == 0)
        {
            g.DrawString("No data yet. Readings are logged while the tray app runs.", Font, axisBrush, rc.Left + 10, rc.Top + 10);
            return;
        }

        // cable periods as blue bands
        using (var cable = new SolidBrush(Color.FromArgb(40, 80, 160, 255)))
            for (int i = 0; i < s.Count; i++)
            {
                if (s[i].Kind == 'W') continue;
                var end = i + 1 < s.Count ? s[i + 1].Time : to;
                float x1 = Math.Max(rc.Left, X(s[i].Time)), x2 = Math.Min(rc.Right, X(end));
                if (x2 > x1) g.FillRectangle(cable, x1, rc.Top, x2 - x1, rc.Height);
            }

        // wireless readings as line segments; gaps longer than 6 h (PC off) are not connected
        using var line = new Pen(Color.FromArgb(40, 150, 70), 2f);
        using var dot = new SolidBrush(Color.FromArgb(40, 150, 70));
        g.SetClip(rc);
        BatterySample? prev = null;
        foreach (var x in s)
        {
            if (x.Kind != 'W') { prev = null; continue; }
            if (prev is not null && (x.Time - prev.Time).TotalHours < 6)
                g.DrawLine(line, X(prev.Time), Y(prev.Percent), X(x.Time), Y(x.Percent));
            else g.FillEllipse(dot, X(x.Time) - 2, Y(x.Percent) - 2, 4, 4);
            prev = x;
        }
        g.ResetClip();
        g.DrawString("green: battery over wireless   blue: on cable", small, axisBrush, rc.Right - 230, rc.Top - 14);
    }
}
