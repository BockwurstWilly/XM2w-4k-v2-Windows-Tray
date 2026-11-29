using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace XM2wBattery;

/// <summary>
/// Listens to the mouse's event collection (usage page 0xFF02, usage 0x01, report 0x03).
/// The mouse sends [03 02 level ...] whenever the CPI button changes the level (found by testing).
/// </summary>
internal sealed class CpiWatcher : IDisposable
{
    private readonly HashSet<string> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileStream> _streams = new();
    private readonly Thread _scan;
    private volatile bool _stop;

    /// <summary>Raised on a background thread with the new level index (0..3).</summary>
    public event Action<int>? LevelChanged;

    public CpiWatcher()
    {
        _scan = new Thread(ScanLoop) { IsBackground = true, Name = "CPI scan" };
        _scan.Start();
    }

    private void ScanLoop()
    {
        while (!_stop)
        {
            try
            {
                foreach (var path in Native.EnumerateHidPaths())
                {
                    if (!path.Contains("vid_3367", StringComparison.OrdinalIgnoreCase)) continue;
                    lock (_open) if (_open.Contains(path)) continue;
                    var h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE,
                        Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
                    if (h.IsInvalid) continue;
                    var caps = new Native.HIDP_CAPS();
                    if (Native.HidD_GetPreparsedData(h, out var pp))
                        try { Native.HidP_GetCaps(pp, ref caps); } finally { Native.HidD_FreePreparsedData(pp); }
                    if (caps.UsagePage != 0xFF02 || caps.Usage != 0x01 || caps.InputReportByteLength == 0) { h.Dispose(); continue; }
                    var fs = new FileStream(h, FileAccess.Read, 1, false);
                    lock (_open) { _open.Add(path); _streams.Add(fs); }
                    int len = caps.InputReportByteLength;
                    new Thread(() => ReadLoop(path, fs, len)) { IsBackground = true, Name = "CPI read" }.Start();
                }
            }
            catch { }
            for (int i = 0; i < 50 && !_stop; i++) Thread.Sleep(100); // rescan every 5 s for a newly plugged cable/dongle
        }
    }

    private void ReadLoop(string path, FileStream fs, int len)
    {
        var buf = new byte[len];
        try
        {
            while (!_stop)
            {
                int n = fs.Read(buf, 0, len);
                if (n <= 0) break;
                if (n >= 3 && buf[0] == 0x03 && buf[1] == 0x02 && buf[2] <= 3)
                    LevelChanged?.Invoke(buf[2]);
            }
        }
        catch { /* device removed */ }
        finally
        {
            lock (_open) { _open.Remove(path); _streams.Remove(fs); }
            try { fs.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        _stop = true;
        lock (_open) foreach (var s in _streams.ToArray()) try { s.Dispose(); } catch { }
    }
}

/// <summary>Small on-screen display that appears above the taskbar without taking focus.</summary>
internal sealed class OsdForm : Form
{
    private string _title = "", _sub = "";
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    private int _ticks;

    public OsdForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(24, 24, 28);
        Size = new Size(260, 86);
        DoubleBuffered = true;
        _timer.Tick += (_, _) =>
        {
            _ticks++;
            if (_ticks > 40) Opacity = Math.Max(0, Opacity - 0.08);
            if (Opacity <= 0) { _timer.Stop(); Hide(); }
        };
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* NOACTIVATE */ | 0x00000080 /* TOOLWINDOW */ | 0x00000020 /* TRANSPARENT */ | 0x00000008 /* TOPMOST */;
            return cp;
        }
    }

    public void ShowText(string title, string sub)
    {
        _title = title; _sub = sub;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int w = Math.Max(DpiScale(220), TextRenderer.MeasureText(title, TitleFont).Width + DpiScale(40));
        Size = new Size(w, DpiScale(86));
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Bottom - Height - DpiScale(60));
        using (var path = Rounded(new Rectangle(0, 0, Width, Height), DpiScale(14))) Region = new Region(path);
        Opacity = 0.92;
        _ticks = 0;
        if (!Visible) Show();
        Invalidate();
        _timer.Start();
    }

    private int DpiScale(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    private Font? _tf, _sf;
    private Font TitleFont => _tf ??= new Font("Segoe UI", 22f, FontStyle.Bold);
    private Font SubFont => _sf ??= new Font("Segoe UI", 10f);

    private static GraphicsPath Rounded(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, rad * 2, rad * 2, 180, 90);
        p.AddArc(r.Right - rad * 2, r.Top, rad * 2, rad * 2, 270, 90);
        p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
        p.AddArc(r.Left, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(e.Graphics, _title, TitleFont, new Rectangle(0, DpiScale(8), Width, DpiScale(44)), Color.White, flags);
        TextRenderer.DrawText(e.Graphics, _sub, SubFont, new Rectangle(0, DpiScale(54), Width, DpiScale(24)), Color.FromArgb(170, 170, 180), flags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _tf?.Dispose(); _sf?.Dispose(); }
        base.Dispose(disposing);
    }
}
