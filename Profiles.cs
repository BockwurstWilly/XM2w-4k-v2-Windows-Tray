using System.Diagnostics;
using System.Runtime.InteropServices;

namespace XM2wBattery;

/// <summary>Named settings blocks in %LOCALAPPDATA%\XM2wBattery\Profiles\*.bin.</summary>
internal static class Profiles
{
    public static string Dir { get { var d = Path.Combine(AppSettings.DataDir, "Profiles"); Directory.CreateDirectory(d); return d; } }

    public static string[] List() =>
        Directory.GetFiles(Dir, "*.bin").Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();

    public static string CleanName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim().Trim('.');
    }

    public static void Save(string name, byte[] block) => File.WriteAllBytes(Path.Combine(Dir, CleanName(name) + ".bin"), block);
    public static void Delete(string name) => File.Delete(Path.Combine(Dir, CleanName(name) + ".bin"));
    public static byte[]? Load(string name)
    {
        var p = Path.Combine(Dir, CleanName(name) + ".bin");
        return File.Exists(p) ? File.ReadAllBytes(p) : null;
    }

    /// <summary>Writes a profile to the mouse (only the changed parts). Returns an error text or null.</summary>
    public static string? Apply(string name)
    {
        var b = Load(name);
        return b is null ? $"Profile \"{name}\" not found" : MouseConfig.ApplyBlock(b);
    }
}

/// <summary>Switches profiles when the foreground program changes.</summary>
internal sealed class AutoProfileWatcher : IDisposable
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1500 };
    private readonly Func<bool> _paused;
    private string? _applied;          // profile last written by the watcher
    private string? _pending;          // profile waiting to be written
    private DateTime _retryAt;
    private bool _busy;

    /// <summary>Raised on the UI thread after a profile was written (name, error or null).</summary>
    public event Action<string, string?>? Applied;

    public AutoProfileWatcher(Func<bool> paused)
    {
        _paused = paused;
        _timer.Tick += (_, _) => Tick();
    }

    public void Start() { _applied = null; _timer.Start(); }
    public void Stop() => _timer.Stop();
    /// <summary>Call after the user changed the mouse by hand, so the next match is written again.</summary>
    public void Forget() => _applied = null;

    public static string? ForegroundExe()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            if (pid == 0) return null;
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName + ".exe";
        }
        catch { return null; }
    }

    private void Tick()
    {
        if (_busy || _paused()) return;
        var exe = ForegroundExe();
        if (exe is null) return;
        // our own windows don't change anything
        if (exe.Equals(Path.GetFileName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase)) return;

        string target = AppSettings.Rules.FirstOrDefault(r => r.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)).Profile
                        ?? AppSettings.DefaultProfile;
        if (string.IsNullOrEmpty(target) || target == _applied) { _pending = null; return; }
        if (target == _pending && DateTime.Now < _retryAt) return;

        _pending = target;
        _busy = true;
        var ui = SynchronizationContext.Current;
        Task.Run(() =>
        {
            string? err;
            try { err = Profiles.Apply(target); } catch (Exception ex) { err = ex.Message; }
            ui?.Post(_ =>
            {
                _busy = false;
                if (err is null) { _applied = target; _pending = null; }
                else _retryAt = DateTime.Now.AddSeconds(30);   // mouse asleep or out of range: try again later
                Applied?.Invoke(target, err);
            }, null);
        });
    }

    public void Dispose() => _timer.Dispose();
}
