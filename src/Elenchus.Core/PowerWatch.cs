using System.Globalization;

namespace Elenchus;

/// What the operator has set for a transmission. Only transmissions with identical settings
/// are compared, so a deliberate change of power, antenna and so on starts a new baseline.
public record TxSettings(string Antenna, string Mode, bool Tune, int Frequency10kHz, string Power, string PowerLimit, string Atu)
{
    /// Modes with a steady carrier, where forward power should hold still. In voice modes it
    /// follows the voice, so only the share reflected can be judged.
    public bool SteadyPower => Tune || Mode is "CW" or "DIGU" or "DIGL" or "RTTY" or "FM" or "NFM" or "DFM";
}

/// Compares each transmit cycle with the first few made with the same settings.
public class PowerWatch
{
    const int BaselineCycles = 3, BadCycles = 2;   // consecutive bad cycles needed to alarm
    const int MinimumSamples = 16;                 // about a second; short CW keying adds up
    const double MinimumWatts = 2;
    const double MinimumShareRise = 0.003;         // ignore tiny changes on a very good match
    const double DriveChange = 0.4, DriveFloor = -40;   // dB, dBFS

    /// Forward in watts, Share is reflected divided by forward, Drive is the audio level.
    record Cycle(double Forward, double Share, double? Drive);

    class Baseline
    {
        public List<Cycle> Learning = new();
        public Cycle? Normal;
        public int LowCount, ReflectedCount;
        public bool LowAlarmed, ReflectedAlarmed;
    }

    readonly double _dropPercent, _risePercent;
    readonly Dictionary<TxSettings, Baseline> _baselines = new();
    readonly List<(double Forward, double Reflected, double? Drive)> _samples = new();
    TxSettings? _settings;

    public PowerWatch(double dropPercent, double risePercent) { _dropPercent = dropPercent; _risePercent = risePercent; }

    public void Sample(TxSettings settings, double forwardWatts, double reflectedWatts, double? drive)
    {
        if (settings != _settings) { _samples.Clear(); _settings = settings; }
        if (forwardWatts >= MinimumWatts && _samples.Count < 5000) _samples.Add((forwardWatts, reflectedWatts, drive));
    }

    /// Throws away what has been gathered, for example while the tuner is working.
    public void Discard() => _samples.Clear();

    public record Result(string? Note, string? Forward, string? Reflected);

    /// Call when a transmission ends. Returns what, if anything, should be logged.
    public Result EndTransmission()
    {
        var nothing = new Result(null, null, null);
        if (_settings is not { } settings || _samples.Count == 0) return nothing;

        // Leave out ramps and key-up gaps.
        double peak = _samples.Max(s => s.Forward);
        var steady = _samples.Where(s => s.Forward >= peak * 0.7).ToList();
        var strong = _samples.Where(s => s.Forward >= peak * 0.5).ToList();
        if (steady.Count < MinimumSamples) return nothing;   // keep them for the next one

        var drives = steady.Where(s => s.Drive is > DriveFloor).Select(s => s.Drive!.Value).ToList();
        var cycle = new Cycle(Median(steady.Select(s => s.Forward)), Median(strong.Select(s => s.Reflected / s.Forward)),
            drives.Count > steady.Count / 2 ? Median(drives) : null);
        _samples.Clear();

        if (!_baselines.TryGetValue(settings, out var b)) _baselines[settings] = b = new Baseline();

        // A change of audio level, such as the WSJT-X power slider, is the operator's doing.
        string? note = null;
        var reference = b.Normal ?? b.Learning.FirstOrDefault();
        if (settings.SteadyPower && !settings.Tune && reference?.Drive is { } was && cycle.Drive is { } now && Math.Abs(now - was) >= DriveChange)
        {
            _baselines[settings] = b = new Baseline();
            note = "Transmit audio level changed, so power is being measured afresh";
        }

        if (b.Normal == null)
        {
            b.Learning.Add(cycle);
            if (b.Learning.Count >= BaselineCycles)
                b.Normal = new Cycle(Median(b.Learning.Select(c => c.Forward)), Median(b.Learning.Select(c => c.Share)),
                    b.Learning[0].Drive);
            return new Result(note, null, null);
        }

        var normal = b.Normal;
        string? low = null, reflected = null;

        double drop = 100 * (1 - cycle.Forward / normal.Forward);
        if (settings.SteadyPower && _dropPercent > 0)
        {
            if (Check(drop >= _dropPercent, drop < _dropPercent / 2, ref b.LowCount, ref b.LowAlarmed))
                low = string.Create(CultureInfo.InvariantCulture,
                    $"Forward power down {drop:0}%: {cycle.Forward:0.0} W, was {normal.Forward:0.0} W with the same settings");
        }

        double rise = normal.Share > 0 ? 100 * (cycle.Share / normal.Share - 1) : 0;
        bool high = rise >= _risePercent && cycle.Share - normal.Share >= MinimumShareRise;
        if (_risePercent > 0 && Check(high, rise < _risePercent / 2, ref b.ReflectedCount, ref b.ReflectedAlarmed))
            reflected = string.Create(CultureInfo.InvariantCulture,
                $"Reflected power up {rise:0}%: {100 * cycle.Share:0.0}% of forward (SWR {Swr(cycle.Share):0.00}), was {100 * normal.Share:0.0}% (SWR {Swr(normal.Share):0.00})");

        return new Result(note, low, reflected);
    }

    /// True once, when a problem has lasted long enough. It can alarm again after recovering.
    static bool Check(bool bad, bool recovered, ref int count, ref bool alarmed)
    {
        count = bad ? count + 1 : 0;
        if (recovered) alarmed = false;
        if (count < BadCycles || alarmed) return false;
        return alarmed = true;
    }

    static double Swr(double share)
    {
        double gamma = Math.Sqrt(Math.Clamp(share, 0, 0.98));
        return (1 + gamma) / (1 - gamma);
    }

    static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        int middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
