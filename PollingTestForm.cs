using System.Diagnostics;
using System.Runtime.InteropServices;

namespace XM2wBattery;

/// <summary>Measures the real report rate of the XM2w with Raw Input while the mouse is moved.</summary>
internal sealed class PollingTestForm : Form
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr hRaw, uint cmd, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, IntPtr data, ref uint size);

    private const int WM_INPUT = 0x00FF;
    private const uint RID_INPUT = 0x10000003, RIDI_DEVICENAME = 0x20000007, RIDEV_INPUTSINK = 0x100, RIDEV_REMOVE = 0x1;

    private readonly Dictionary<IntPtr, bool> _isXm2w = new();
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private readonly Queue<long> _recent = new();         // timestamps (ticks) of the last 250 ms
    private readonly List<double> _samples = new();       // rates measured while moving
    private double _peak;
    private IntPtr _buf = Marshal.AllocHGlobal(256);
    private uint _bufSize = 256;

    private readonly Label _now = new() { AutoSize = false, Dock = DockStyle.Top, Height = 80, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 30f, FontStyle.Bold) };
    private readonly Label _stats = new() { AutoSize = false, Dock = DockStyle.Top, Height = 50, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Label _hint = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DimGray };
    private readonly System.Windows.Forms.Timer _ui = new() { Interval = 100 };

    public PollingTestForm()
    {
        Text = "XM2w Battery Tray – Polling rate test";
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 330);
        StartPosition = FormStartPosition.CenterScreen;
        var cfg = MouseConfig.LastKnown;
        string set = cfg is null ? "" : $"\nSet in the mouse: {MouseConfig.PollingRates.FirstOrDefault(r => r.Code == cfg.PollingCode).Name ?? "unknown"}"
            + (Xm2w.IsWired() ? "\nConnected by cable: the mouse always reports at 1000 Hz here." : "");
        _hint.Text = "Move the XM2w quickly in circles.\nOnly reports of the XM2w are counted." + set;
        var reset = new Button { Text = "Reset", AutoSize = true, Dock = DockStyle.Bottom };
        reset.Click += (_, _) => { _samples.Clear(); _peak = 0; };
        Controls.Add(_hint);
        Controls.Add(reset);
        Controls.Add(_stats);
        Controls.Add(_now);
        _now.Text = "– Hz";
        _ui.Tick += (_, _) => UpdateUi();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var d = new[] { new RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = RIDEV_INPUTSINK, Target = Handle } };
        RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        _ui.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _ui.Stop();
        var d = new[] { new RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = RIDEV_REMOVE, Target = IntPtr.Zero } };
        RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        base.OnFormClosed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT)
        {
            int hdr = IntPtr.Size == 8 ? 24 : 16;
            uint size = _bufSize;
            if (GetRawInputData(m.LParam, RID_INPUT, _buf, ref size, (uint)hdr) != uint.MaxValue && size >= hdr)
            {
                IntPtr dev = Marshal.ReadIntPtr(_buf, 8);
                if (IsXm2w(dev)) _recent.Enqueue(_sw.ElapsedTicks);
            }
        }
        base.WndProc(ref m);
    }

    private bool IsXm2w(IntPtr dev)
    {
        if (_isXm2w.TryGetValue(dev, out var v)) return v;
        uint n = 0;
        GetRawInputDeviceInfo(dev, RIDI_DEVICENAME, IntPtr.Zero, ref n);
        string name = "";
        if (n > 0)
        {
            var p = Marshal.AllocHGlobal((int)n * 2);
            try { if (GetRawInputDeviceInfo(dev, RIDI_DEVICENAME, p, ref n) != uint.MaxValue) name = Marshal.PtrToStringUni(p) ?? ""; }
            finally { Marshal.FreeHGlobal(p); }
        }
        v = name.Contains("VID_3367", StringComparison.OrdinalIgnoreCase);
        _isXm2w[dev] = v;
        return v;
    }

    private void UpdateUi()
    {
        long now = _sw.ElapsedTicks, win = Stopwatch.Frequency / 4;
        while (_recent.Count > 0 && now - _recent.Peek() > win) _recent.Dequeue();
        double rate = _recent.Count * 4.0;
        bool moving = _recent.Count > 1 && now - _recent.Last() < Stopwatch.Frequency / 20;
        if (moving && rate > 50)
        {
            _samples.Add(rate);
            if (_samples.Count > 600) _samples.RemoveAt(0);
            _peak = Math.Max(_peak, rate);
            _now.Text = $"{rate:0} Hz";
        }
        else _now.Text = "– Hz";
        if (_samples.Count > 0)
        {
            var sorted = _samples.OrderBy(x => x).ToList();
            _stats.Text = $"Average while moving: {_samples.Average():0} Hz   ·   Median: {sorted[sorted.Count / 2]:0} Hz   ·   Peak: {_peak:0} Hz";
        }
        else _stats.Text = "Waiting for movement …";
    }

    protected override void Dispose(bool disposing)
    {
        if (_buf != IntPtr.Zero) { Marshal.FreeHGlobal(_buf); _buf = IntPtr.Zero; }
        if (disposing) _ui.Dispose();
        base.Dispose(disposing);
    }
}
