using System.Globalization;

namespace XM2wBattery;

/// <summary>Kind of a history sample: W = wireless reading, C = on cable and charging, F = on cable and full.</summary>
internal sealed record BatterySample(DateTime Time, int Percent, char Kind);

/// <summary>Battery log (CSV in %LOCALAPPDATA%\XM2wBattery) and runtime estimate.</summary>
internal static class BatteryHistory
{
    private static readonly object Lock = new();
    private static List<BatterySample>? _samples;
    private static string FilePath => Path.Combine(AppSettings.DataDir, "battery-history.csv");
    private const int KeepDays = 90;

    public static List<BatterySample> Samples
    {
        get { lock (Lock) return new List<BatterySample>(Load()); }
    }

    private static List<BatterySample> Load()
    {
        if (_samples is not null) return _samples;
        _samples = new List<BatterySample>();
        try
        {
            if (File.Exists(FilePath))
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var p = line.Split(',');
                    if (p.Length == 3 && DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)
                        && int.TryParse(p[1], out var pct) && p[2].Length == 1)
                        _samples.Add(new BatterySample(t, pct, p[2][0]));
                }
            var cut = DateTime.Now.AddDays(-KeepDays);
            if (_samples.Count > 0 && _samples[0].Time < cut)
            {
                _samples.RemoveAll(s => s.Time < cut);
                File.WriteAllLines(FilePath, _samples.Select(Format));
            }
        }
        catch { /* a broken log must never stop the app */ }
        return _samples;
    }

    private static string Format(BatterySample s) => $"{s.Time:yyyy-MM-ddTHH:mm:ss},{s.Percent},{s.Kind}";

    public static void Add(BatteryStatus st)
    {
        if (st.Percent is not int p || st.Connection == Connection.None) return;
        char kind = st.Connection == Connection.Wireless ? 'W' : st.Charging ? 'C' : 'F';
        if (kind != 'W') p = kind == 'F' ? 100 : (Settings.LastWireless.Percent ?? p);
        lock (Lock)
        {
            var list = Load();
            var last = list.LastOrDefault();
            // keep the file small: same value and kind within 10 minutes is not logged again
            if (last is not null && last.Kind == kind && last.Percent == p && (DateTime.Now - last.Time).TotalMinutes < 10) return;
            var s = new BatterySample(DateTime.Now, p, kind);
            list.Add(s);
            try { File.AppendAllText(FilePath, Format(s) + Environment.NewLine); } catch { }
        }
    }

    /// <summary>
    /// Drain since the last charge: percent per hour (wall-clock time, so idle and sleep count too)
    /// and the estimated remaining hours. Null while there is not enough data.
    /// </summary>
    public static (double PerHour, double RemainingHours, int CurrentPercent)? Estimate()
    {
        List<BatterySample> s;
        lock (Lock) s = Load().ToList();
        // walk back to the start of the current discharge (cable or a rise in percent ends it)
        int end = s.Count - 1;
        if (end < 1 || s[end].Kind != 'W') return null;
        int start = end;
        while (start > 0 && s[start - 1].Kind == 'W' && s[start - 1].Percent >= s[start].Percent - 1) start--;
        var a = s[start]; var b = s[end];
        double hours = (b.Time - a.Time).TotalHours;
        int drop = a.Percent - b.Percent;
        if (hours < 1 || drop < 3) return null;
        double rate = drop / hours;
        return (rate, b.Percent / rate, b.Percent);
    }

    public static string FormatDuration(double hours)
    {
        if (hours >= 48) return $"about {Math.Round(hours / 24)} days";
        if (hours >= 20) return $"about {hours / 24:0.0} days";
        if (hours >= 1) return $"about {Math.Round(hours)} h";
        return "less than 1 h";
    }
}
