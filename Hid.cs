using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace XM2wBattery;

/// <summary>Minimal Win32 HID access (SetupAPI + hid.dll).</summary>
internal static class Native
{
    public const uint DIGCF_PRESENT = 0x02, DIGCF_DEVICEINTERFACE = 0x10;
    public const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    public const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr data, ref HIDP_CAPS caps);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr parent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, uint idx, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int required, IntPtr devInfo);
    [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);

    public static IEnumerable<string> EnumerateHidPaths()
    {
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == new IntPtr(-1)) yield break;
        try
        {
            var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref d); i++)
            {
                SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                if (req <= 0) continue;
                var buf = Marshal.AllocHGlobal(req);
                try
                {
                    // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 on x64, 6 on x86
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out _, IntPtr.Zero))
                    {
                        var path = Marshal.PtrToStringUni(buf + 4);
                        if (!string.IsNullOrEmpty(path)) yield return path;
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }
}

internal enum Connection { None, Wireless, Wired }

internal sealed record BatteryStatus(Connection Connection, int? Percent, bool Charging, string? Error = null);

/// <summary>
/// Talks to the Endgame Gear XM2w 4k v2 using the same vendor protocol as the official tool:
/// 64-byte feature report 0xA1 on the HID collection with usage page 0xFF01 / usage 0x02.
/// Battery: SetFeature [A1 B4 00..], wait, GetFeature [A1 ..] -> [1] = status (1 = OK, 3 = busy), [16] = percent.
/// </summary>
internal static class Xm2w
{
    public const ushort Vid = 0x3367;
    public const ushort PidWired = 0x1982;     // mouse via USB cable
    public const ushort PidDongle = 0x1970;    // 4K wireless dongle
    private const byte ReportId = 0xA1;
    private const byte CmdBattery = 0xB4;
    private static readonly object Gate = new();

    private sealed record Dev(string Path, ushort Pid, int FeatureLen);

    private static List<Dev> FindDevices()
    {
        var list = new List<Dev>();
        foreach (var path in Native.EnumerateHidPaths())
        {
            if (!path.Contains("vid_3367", StringComparison.OrdinalIgnoreCase)) continue;
            using var h = Native.CreateFile(path, 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid) continue;
            var attr = new Native.HIDD_ATTRIBUTES { Size = Marshal.SizeOf<Native.HIDD_ATTRIBUTES>() };
            if (!Native.HidD_GetAttributes(h, ref attr) || attr.VendorID != Vid) continue;
            if (attr.ProductID != PidWired && attr.ProductID != PidDongle) continue;
            if (!Native.HidD_GetPreparsedData(h, out var pp)) continue;
            var caps = new Native.HIDP_CAPS();
            try { Native.HidP_GetCaps(pp, ref caps); } finally { Native.HidD_FreePreparsedData(pp); }
            if (caps.UsagePage == 0xFF01 && caps.Usage == 0x02)
                list.Add(new Dev(path, attr.ProductID, 64 /* report 0xA1 is 64 bytes, as in the official tool */));
        }
        // Prefer the cable: it also tells us whether the mouse is charging.
        return list.OrderBy(d => d.Pid == PidWired ? 0 : 1).ToList();
    }

    /// <summary>Diagnostics: query every matching collection separately.</summary>
    public static IEnumerable<string> ProbeAll()
    {
        foreach (var dev in FindDevices())
        {
            string r;
            try { r = ReadBattery(dev)?.ToString() ?? "no answer"; } catch (Exception ex) { r = ex.Message; }
            yield return $"PID {dev.Pid:X4} (feature length {dev.FeatureLen}): {r}";
        }
    }

    /// <summary>Diagnostics: print every input report of all vendor collections for a while.</summary>
    public static void Listen(int seconds)
    {
        var tasks = new List<Task>();
        var end = DateTime.Now.AddSeconds(seconds);
        foreach (var path in Native.EnumerateHidPaths())
        {
            if (!path.Contains("vid_3367", StringComparison.OrdinalIgnoreCase)) continue;
            var h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE,
                IntPtr.Zero, Native.OPEN_EXISTING, 0x40000000 /* overlapped */, IntPtr.Zero);
            if (h.IsInvalid) { Console.WriteLine($"cannot open {path}"); continue; }
            if (!Native.HidD_GetPreparsedData(h, out var pp)) continue;
            var caps = new Native.HIDP_CAPS();
            try { Native.HidP_GetCaps(pp, ref caps); } finally { Native.HidD_FreePreparsedData(pp); }
            Console.WriteLine($"open {caps.UsagePage:X4}/{caps.Usage:X2} in={caps.InputReportByteLength} {path}");
            if (caps.InputReportByteLength == 0) { h.Dispose(); continue; }
            var fs = new FileStream(h, FileAccess.Read, 1, true);
            int len = caps.InputReportByteLength; string tag = $"{caps.UsagePage:X4}/{caps.Usage:X2}";
            tasks.Add(Task.Run(async () =>
            {
                var buf = new byte[len];
                while (DateTime.Now < end)
                {
                    using var cts = new CancellationTokenSource(end - DateTime.Now);
                    int n;
                    try { n = await fs.ReadAsync(buf, cts.Token); } catch { break; }
                    int last = Array.FindLastIndex(buf, b => b != 0);
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {tag}: {BitConverter.ToString(buf, 0, Math.Max(last + 1, Math.Min(n, 8)))}");
                }
            }));
        }
        Task.WaitAll(tasks.ToArray());
    }

    /// <summary>Reads the 1024-byte settings block (cmd 0x12, answer in report 0xA0 / 1041 bytes).</summary>
    public static byte[]? ReadConfigBlock()
    {
        lock (Gate)
        {
            foreach (var dev in FindDevices())
            {
                using var h = Native.CreateFile(dev.Path, Native.GENERIC_READ | Native.GENERIC_WRITE,
                    Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
                if (h.IsInvalid) continue;
                for (int round = 0; round < 2; round++)
                {
                    if (round == 1 && (dev.Pid == PidWired || !Wake(h))) break;
                    var cmd = new byte[64]; cmd[0] = ReportId; cmd[1] = 0x12;
                    if (!Native.HidD_SetFeature(h, cmd, 64)) break;
                    Thread.Sleep(dev.Pid == PidWired ? 150 : 400);
                    var resp = new byte[0x411];
                    for (int attempt = 0; attempt < 4; attempt++)
                    {
                        Array.Clear(resp); resp[0] = 0xA0;
                        if (Native.HidD_GetFeature(h, resp, resp.Length) && resp[1] == 1)
                            return resp[0x10..0x410];
                        Thread.Sleep(200);
                    }
                }
            }
            return null;
        }
    }

    /// <summary>
    /// Sends one 64-byte 0xA1 command packet and reads the 0xA1 answer, like the official tool
    /// (SetFeature, wait, GetFeature; status byte 1 = OK, 3 = busy -> retry).
    /// Returns the answer (64 bytes) or null when the mouse did not confirm.
    /// </summary>
    public static byte[]? Transact(byte[] packet, int waitMs)
    {
        if (packet.Length != 64 || packet[0] != ReportId) throw new ArgumentException("packet must be 64 bytes, report 0xA1");
        lock (Gate)
        {
            var devs = FindDevices();
            foreach (var dev in devs)
            {
                using var h = Native.CreateFile(dev.Path, Native.GENERIC_READ | Native.GENERIC_WRITE,
                    Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
                if (h.IsInvalid) continue;
                for (int round = 0; round < 2; round++)
                {
                    var (resp, status) = SendAndRead(h, packet, waitMs);
                    if (resp is not null) return resp;
                    // 0x08: the dongle has not set up the link to the mouse yet (e.g. after a reboot)
                    if (round == 1 || status != StatusLinkDown || dev.Pid == PidWired || !Wake(h)) break;
                }
                return null; // command reached this device but was not confirmed: don't try another path
            }
            return null;
        }
    }

    private const byte StatusOk = 0x01, StatusBusy = 0x03, StatusLinkDown = 0x08;

    /// <summary>SetFeature, wait, GetFeature with retries while busy. Returns the answer or null plus the last status byte.</summary>
    private static (byte[]? Resp, byte Status) SendAndRead(Microsoft.Win32.SafeHandles.SafeFileHandle h, byte[] packet, int waitMs)
    {
        bool sent = false;
        for (int i = 0; i < 4 && !sent; i++)
        {
            sent = Native.HidD_SetFeature(h, (byte[])packet.Clone(), packet.Length);
            if (!sent) Thread.Sleep(50);
        }
        if (!sent) return (null, 0);
        Thread.Sleep(waitMs);
        var resp = new byte[packet.Length];
        byte status = 0;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            Array.Clear(resp); resp[0] = ReportId;
            if (Native.HidD_GetFeature(h, resp, resp.Length))
            {
                status = resp[1];
                if (status == StatusOk) return (resp, status);
                if (status != StatusBusy) break;
            }
            Thread.Sleep(Math.Min(waitMs, 400) + attempt * 200);
        }
        return (null, status);
    }

    /// <summary>
    /// After a reboot the 4K dongle answers every command with status 0x08 until it gets the link command
    /// 0F 0F (found by testing; the official tool sends it before writing). Returns true when the dongle confirmed.
    /// </summary>
    private static bool Wake(Microsoft.Win32.SafeHandles.SafeFileHandle h)
    {
        var p = new byte[64]; p[0] = ReportId; p[1] = 0x0F; p[2] = 0x0F;
        return SendAndRead(h, p, 300).Resp is not null;
    }

    public static bool IsWired()
    {
        lock (Gate) return FindDevices().FirstOrDefault()?.Pid == PidWired;
    }

    public static BatteryStatus Query()
    {
        lock (Gate)
        {
            var devs = FindDevices();
            if (devs.Count == 0) return new BatteryStatus(Connection.None, null, false, "Mouse/dongle not found");
            string? lastErr = null;
            foreach (var dev in devs)
            {
                var conn = dev.Pid == PidWired ? Connection.Wired : Connection.Wireless;
                try
                {
                    int? pct = ReadBattery(dev);
                    if (pct is null) { lastErr = "No answer (mouse off / asleep?)"; continue; }
                    int p = Math.Min(pct.Value, 100);
                    // Same rule as the official tool: on cable, below 100 % means charging.
                    return new BatteryStatus(conn, p, conn == Connection.Wired && p < 100);
                }
                catch (Exception ex) { lastErr = ex.Message; }
            }
            return new BatteryStatus(devs[0].Pid == PidWired ? Connection.Wired : Connection.Wireless, null, false, lastErr);
        }
    }

    private static int? ReadBattery(Dev dev)
    {
        using var h = Native.CreateFile(dev.Path, Native.GENERIC_READ | Native.GENERIC_WRITE,
            Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open device");

        var cmd = new byte[dev.FeatureLen];
        cmd[0] = ReportId; cmd[1] = CmdBattery;
        var (resp, status) = SendAndRead(h, cmd, 350);
        if (resp is null && status == StatusLinkDown && dev.Pid != PidWired && Wake(h))
            (resp, _) = SendAndRead(h, cmd, 350);
        return resp?[16];
    }
}
