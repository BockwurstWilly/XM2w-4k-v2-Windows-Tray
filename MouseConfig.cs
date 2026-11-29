namespace XM2wBattery;

/// <summary>
/// The mouse's 1024-byte settings block (read with cmd 0x12) with typed accessors.
/// Layout and write commands reverse-engineered from the official XM2w 4k v2 tool v1.02.
/// All edits happen on the raw block; Apply() sends only the command groups whose bytes changed.
/// </summary>
internal sealed class MouseConfig
{
    public byte[] B { get; }
    private readonly byte[] _orig;

    private MouseConfig(byte[] block) { B = (byte[])block.Clone(); _orig = (byte[])block.Clone(); }

    public static MouseConfig? Read()
    {
        var b = Xm2w.ReadConfigBlock();
        if (b is null) return null;
        LastKnown = new MouseConfig(b);
        return new MouseConfig(b);
    }

    /// <summary>Copy of the last block read from the mouse (for the CPI display). Read-only use.</summary>
    public static MouseConfig? LastKnown { get; private set; }

    /// <summary>Writes a complete block (profile) to the mouse; only the changed parts are sent.</summary>
    public static string? ApplyBlock(byte[] block)
    {
        if (block.Length != 0x400) return "Invalid profile file";
        var cur = Read();
        if (cur is null) return "Mouse not reachable";
        byte polling = cur.B[0x05];
        Array.Copy(block, cur.B, 0x400);
        if (Xm2w.IsWired()) cur.B[0x05] = polling; // polling rate can't be set on cable; keep the stored wireless value
        var err = cur.Apply();
        if (err is null) LastKnown = new MouseConfig(cur.B);
        return err;
    }

    public byte[] Original => (byte[])_orig.Clone();
    public static MouseConfig FromBlock(byte[] block) => new(block);

    // ---------- simple fields ----------
    public sbyte AngleTuning { get => (sbyte)B[0x01]; set => B[0x01] = (byte)Math.Clamp((int)value, -127, 127); }

    public bool DeepSleepOn { get => (B[0x03] & 0x80) == 0; set => B[0x03] = (byte)(value ? B[0x03] & 0x7F : B[0x03] | 0x80); }
    public int DeepSleepMinutes { get => Math.Clamp(B[0x03] & 0x7F, 1, 120); set => B[0x03] = (byte)((B[0x03] & 0x80) | Math.Clamp(value, 1, 120)); }
    public bool PowerSavingOn { get => (B[0x04] & 0x80) == 0; set => B[0x04] = (byte)(value ? B[0x04] & 0x7F : B[0x04] | 0x80); }
    public int PowerSavingMinutes { get => Math.Clamp(B[0x04] & 0x7F, 1, 120); set => B[0x04] = (byte)((B[0x04] & 0x80) | Math.Clamp(value, 1, 120)); }

    public static readonly (byte Code, string Name)[] PollingRates =
    {
        (0x02, "4000 Hz (no power saving)"),
        (0x04, "2000 Hz (no power saving)"),
        (0x08, "1000 Hz (no power saving)"),
        (0x80, "1000 Hz (power saving)"),
        (0x40, "125 Hz (office mode)"),
    };
    public byte PollingCode { get => B[0x05]; set => B[0x05] = value; }

    private bool Flag(int bit) => (B[0x06] & (1 << bit)) != 0;
    private void SetFlag(int bit, bool v) => B[0x06] = (byte)(v ? B[0x06] | (1 << bit) : B[0x06] & ~(1 << bit));
    public bool SlamclickFilter { get => Flag(0); set => SetFlag(0, value); }
    public bool MulticlickUnlocked { get => Flag(5); set => SetFlag(5, value); }
    public bool ForceMaxFps { get => Flag(6); set => SetFlag(6, value); }

    public bool LedOffOnLiftOff { get => B[0x08] == 0; set => B[0x08] = (byte)(value ? 0 : 1); }

    public static readonly string[] LodNormal = { "0.7 mm", "0.8 mm", "0.9 mm", "1.0 mm", "1.1 mm", "1.2 mm", "1.3 mm", "1.4 mm", "1.5 mm", "1.6 mm", "1.7 mm" };
    public static readonly string[] LodGlass = { "1.0 mm", "2.0 mm" };
    /// <summary>Raw LOD byte. Normal: index 0..10. Glass mode: 1 = 1.0 mm, 2 = 2.0 mm.</summary>
    public byte LodRaw { get => B[0x09]; set => B[0x09] = value; }

    public bool AngleSnapping { get => B[0x0A] != 0; set => B[0x0A] = (byte)(value ? 1 : 0); }
    public bool RippleControl { get => B[0x0B] != 0; set => B[0x0B] = (byte)(value ? 1 : 0); }
    public bool MotionSync { get => B[0x0C] != 0; set => B[0x0C] = (byte)(value ? 1 : 0); }
    public int ActiveCpiLevel { get => Math.Clamp((int)B[0x0D], 0, 3); set => B[0x0D] = (byte)Math.Clamp(value, 0, 3); }
    public int CpiLevelCount { get => Math.Clamp((int)B[0x0E], 1, 4); set => B[0x0E] = (byte)Math.Clamp(value, 1, 4); }

    public bool GlassMode
    {
        get => B[0x6F] != 0;
        set
        {
            if (value == GlassMode) return;
            // same LOD conversion as the official tool
            if (value) LodRaw = (byte)(LodRaw <= 7 ? 1 : 2);
            else LodRaw = (byte)(LodRaw == 2 ? 10 : 3);
            B[0x6F] = (byte)(value ? 1 : 0);
        }
    }

    // ---------- CPI ----------
    private static int CpiBase(int level) => 0x23 + level * 5;
    public int CpiX(int level) => B[CpiBase(level) + 1] | B[CpiBase(level) + 2] << 8;
    public int CpiY(int level) => B[CpiBase(level) + 3] | B[CpiBase(level) + 4] << 8;
    public void SetCpi(int level, int x, int y)
    {
        x = NormalizeCpi(x); y = NormalizeCpi(y);
        int o = CpiBase(level);
        B[o] = (byte)(x != y ? 1 : 0);
        B[o + 1] = (byte)x; B[o + 2] = (byte)(x >> 8);
        B[o + 3] = (byte)y; B[o + 4] = (byte)(y >> 8);
    }
    public static int NormalizeCpi(int v)
    {
        v = Math.Clamp(v, 10, 30000);
        return v <= 10000 ? (int)Math.Round(v / 10.0) * 10 : (int)Math.Round(v / 50.0) * 50;
    }

    // ---------- buttons ----------
    // 8 groups x 7 bytes from 0x37: [type, val, w1 lo, w1 hi, w2 lo, w2 hi, filter]
    public enum Group { Left = 0, Right = 1, Middle = 2, Back = 3, Forward = 4, CpiButton = 5, WheelUp = 6, WheelDown = 7 }
    private static int GroupBase(Group g) => 0x37 + (int)g * 7;

    public sealed record ButtonAction(string Name, byte[] Code);
    public static readonly ButtonAction[] Actions =
    {
        new("Left click", new byte[] { 0x00, 0x01 }),
        new("Right click", new byte[] { 0x00, 0x02 }),
        new("Middle click", new byte[] { 0x00, 0x04 }),
        new("Back", new byte[] { 0x00, 0x08 }),
        new("Forward", new byte[] { 0x00, 0x10 }),
        new("Scroll up", new byte[] { 0x01, 0x01 }),
        new("Scroll down", new byte[] { 0x01, 0xFF }),
        new("CPI cycle", new byte[] { 0x09, 0xF1 }),
        new("Play/Pause", new byte[] { 0x20, 0xCD }),
        new("Next track", new byte[] { 0x20, 0xB5 }),
        new("Previous track", new byte[] { 0x20, 0xB6 }),
        new("Mute", new byte[] { 0x20, 0xE2 }),
        new("Volume up", new byte[] { 0x20, 0xE9 }),
        new("Volume down", new byte[] { 0x20, 0xEA }),
        new("Browser", new byte[] { 0x18, 0x96, 0x01, 0x00 }),
        new("Explorer", new byte[] { 0x18, 0x94, 0x01, 0x00 }),
        new("Disabled", new byte[] { 0xFF, 0x00 }),
    };

    /// <summary>Index into Actions, or -1 for an action this tool doesn't edit (keyboard key, fixed CPI).</summary>
    public int GetAction(Group g)
    {
        int o = GroupBase(g);
        for (int i = 0; i < Actions.Length; i++)
        {
            var c = Actions[i].Code;
            bool match = true;
            for (int k = 0; k < 6; k++)
                if (B[o + k] != (k < c.Length ? c[k] : 0)) { match = false; break; }
            if (match) return i;
        }
        return -1;
    }
    public string DescribeRaw(Group g)
    {
        int o = GroupBase(g);
        return B[o] switch
        {
            0x02 => "Keyboard key",
            0x0C => $"Fixed CPI ({B[o + 2] | B[o + 3] << 8})",
            _ => $"Other ({B[o]:X2} {B[o + 1]:X2})",
        };
    }
    public void SetAction(Group g, int index)
    {
        int o = GroupBase(g);
        var c = Actions[index].Code;
        for (int k = 0; k < 6; k++) B[o + k] = k < c.Length ? c[k] : (byte)0;
    }

    // Multiclick filter (0..25) is the last byte of groups 0..4; Left/Right share it with SPDT (0xF0 safe, 0xF1 speed).
    public int GetFilter(Group g) { int v = B[GroupBase(g) + 6]; return v >= 0xF0 ? 8 : v; }
    public void SetFilter(Group g, int v) => B[GroupBase(g) + 6] = (byte)Math.Clamp(v, 0, 25);
    /// <summary>0 = off, 1 = GX Speed (0xF1), 2 = GX Safe (0xF0). Only Left/Right.</summary>
    public int GetSpdt(Group g) => B[GroupBase(g) + 6] switch { 0xF1 => 1, 0xF0 => 2, _ => 0 };
    public void SetSpdt(Group g, int mode, int filterWhenOff)
    {
        B[GroupBase(g) + 6] = mode switch { 1 => 0xF1, 2 => 0xF0, _ => (byte)Math.Clamp(filterWhenOff, 0, 25) };
    }

    // ---------- writing ----------
    private static byte[] Header(byte cmd, byte len, byte chunk = 0)
    {
        var p = new byte[64];
        p[0] = 0xA1; p[1] = cmd; p[2] = 0x0F; p[3] = len; p[6] = chunk;
        return p;
    }

    private bool Changed(params (int from, int to)[] ranges)
    {
        foreach (var (f, t) in ranges)
            for (int i = f; i <= t; i++) if (B[i] != _orig[i]) return true;
        return false;
    }

    public bool IsDirty => !B.AsSpan().SequenceEqual(_orig);

    private byte[] Packet14()
    {
        var p = Header(0x14, 0x1C);
        byte[] head = { B[0x07], B[0x08], B[0x09], B[0x0A], B[0x0B], B[0x01], B[0x0E], B[0x0D] };
        head.CopyTo(p, 0x10);
        Array.Copy(B, 0x23, p, 0x18, 20);
        return p;
    }

    private byte[] Packet15()
    {
        var p = Header(0x15, 0x0A); // the tool sends 11 data bytes although the length byte says 10
        byte[] d = { B[0x0C], B[0x05], B[0x06], B[0x04], B[0x3D], B[0x44], B[0x4B], B[0x52], B[0x59], B[0x03], B[0x6F] };
        d.CopyTo(p, 0x10);
        return p;
    }

    private byte[] Packet16(int chunk)
    {
        var p = Header(0x16, 0x1C, (byte)chunk);
        Array.Copy(B, chunk == 1 ? 0x37 : 0x53, p, 0x10, 28);
        return p;
    }

    /// <summary>Sends the changed command groups in the tool's order (0x14, 0x15, 0x16). Returns an error text or null.</summary>
    public string? Apply(bool force = false)
    {
        bool wired = Xm2w.IsWired();
        int t = wired ? 500 : 880;

        bool need14 = force || Changed((0x01, 0x01), (0x07, 0x0B), (0x0D, 0x36));
        bool need15 = force || Changed((0x03, 0x06), (0x0C, 0x0C), (0x3D, 0x3D), (0x44, 0x44), (0x4B, 0x4B), (0x52, 0x52), (0x59, 0x59), (0x6F, 0x6F));
        bool need16 = force || Changed((0x37, 0x6E));
        if (!need14 && !need15 && !need16) return null;

        if (!wired && !ConnectionOk()) return "Mouse does not answer via the dongle (is it switched on / was it moved?)";
        if (need14 && Xm2w.Transact(Packet14(), t) is null) return "Basic settings (CPI/LOD) were not confirmed";
        if (need15)
        {
            if (!wired && !ConnectionOk()) return "Connection lost";
            if (Xm2w.Transact(Packet15(), t) is null) return "Advanced settings were not confirmed";
        }
        if (need16)
        {
            for (int c = 1; c <= 2; c++)
            {
                if (!wired && !ConnectionOk()) return "Connection lost";
                if (Xm2w.Transact(Packet16(c), t) is null) return $"Button mapping (part {c}) was not confirmed";
                Thread.Sleep(100);
            }
        }
        Array.Copy(B, _orig, B.Length);
        return null;
    }

    private static bool ConnectionOk()
    {
        foreach (byte sub in new byte[] { 0x01, 0x0F })
        {
            var p = new byte[64]; p[0] = 0xA1; p[1] = 0x0F; p[2] = sub;
            if (Xm2w.Transact(p, 300) is not null) return true;
        }
        return false;
    }

    /// <summary>Factory reset (cmd 0x13), as the tool's "Factory Reset" button.</summary>
    public static bool FactoryReset()
    {
        bool wired = Xm2w.IsWired();
        if (!wired && !ConnectionOk()) return false;
        var p = new byte[64]; p[0] = 0xA1; p[1] = 0x13;
        return Xm2w.Transact(p, wired ? 800 : 1080) is not null;
    }

    /// <summary>Writes a previously saved block back (restore a backup).</summary>
    public static string? RestoreBlock(byte[] block)
    {
        if (block.Length != 0x400) return "Invalid backup file";
        var cur = Read();
        if (cur is null) return "Mouse not reachable";
        Array.Copy(block, cur.B, 0x400);
        return cur.Apply(force: true);
    }
}
