using Microsoft.Win32;

namespace XM2wBattery;

/// <summary>App options stored in HKCU\Software\XM2wBattery.</summary>
internal static class AppSettings
{
    private const string Key = @"Software\XM2wBattery";

    public static string DataDir
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XM2wBattery");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    private static int GetInt(string n, int d) { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(n) is int v ? v : d; }
    private static void SetInt(string n, int v) { using var k = Registry.CurrentUser.CreateSubKey(Key); k.SetValue(n, v, RegistryValueKind.DWord); }
    private static string GetStr(string n, string d) { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(n) as string ?? d; }
    private static void SetStr(string n, string v) { using var k = Registry.CurrentUser.CreateSubKey(Key); k.SetValue(n, v); }
    private static bool GetBool(string n, bool d) => GetInt(n, d ? 1 : 0) != 0;
    private static void SetBool(string n, bool v) => SetInt(n, v ? 1 : 0);

    public static int WarnHigh { get => Math.Clamp(GetInt("WarnHigh", 20), 0, 100); set => SetInt("WarnHigh", value); }
    public static int WarnLow { get => Math.Clamp(GetInt("WarnLow", 10), 0, 100); set => SetInt("WarnLow", value); }
    public static bool NotifyFull { get => GetBool("NotifyFull", true); set => SetBool("NotifyFull", value); }
    public static bool CpiOsd { get => GetBool("CpiOsd", true); set => SetBool("CpiOsd", value); }
    public static bool UpdateCheck { get => GetBool("UpdateCheck", true); set => SetBool("UpdateCheck", value); }
    public static string SkippedVersion { get => GetStr("SkippedVersion", ""); set => SetStr("SkippedVersion", value); }

    public static bool AutoProfiles { get => GetBool("AutoProfiles", false); set => SetBool("AutoProfiles", value); }
    /// <summary>Profile applied when no rule matches; empty = leave the mouse as it is.</summary>
    public static string DefaultProfile { get => GetStr("DefaultProfile", ""); set => SetStr("DefaultProfile", value); }

    /// <summary>Rules "program.exe" -> profile name, stored as lines "exe|profile".</summary>
    public static List<(string Exe, string Profile)> Rules
    {
        get => GetStr("ProfileRules", "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('|'))
            .Where(p => p.Length == 2 && p[0].Length > 0 && p[1].Length > 0)
            .Select(p => (p[0].Trim(), p[1].Trim()))
            .ToList();
        set => SetStr("ProfileRules", string.Join("\n", value.Select(r => $"{r.Exe}|{r.Profile}")));
    }
}
