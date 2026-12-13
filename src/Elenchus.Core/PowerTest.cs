using System.Globalization;
using System.Text;

namespace Elenchus;

/// A SmartSDR or Maestro session that the test works through.
public record GuiClient(string Handle, string ClientId, string Program, string Station)
{
    public override string ToString() => $"{(Station == "" ? Program : Station)} ({Program})".Replace('\u007f', ' ');
}

/// What the radio says right now. Power is in watts.
public record RadioState(
    string Interlock, string Reason, string Atu, long MeterPackets,
    IReadOnlyDictionary<string, string> Transmit, IReadOnlyDictionary<string, string> Info,
    IReadOnlyDictionary<string, string>? TxSlice, string? TxSliceNumber, string InterlockTimeout,
    double? Forward, double? Reflected, double? Swr, double? PaVolts, double? CpuVolts, double? PaAmps, double? PaTemp)
{
    public bool Transmitting => Interlock is "TRANSMITTING" or "PTT_REQUESTED" or "UNKEY_REQUESTED";
}

/// The little of a connection that the test needs, so it can be tried against a pretend radio.
public interface IRadioControl
{
    Task SendAsync(string command);
    List<GuiClient> GuiClients();
    RadioState State(string clientHandle);
    IReadOnlyList<string> ProblemsSince(DateTime time);
}

public record TestBand(string Name, double Mhz)
{
    /// The centre of each band in North America, except 6 m. 60 m is not tested.
    public static readonly TestBand[] All =
    [
        new("160 m", 1.900), new("80 m", 3.750), new("40 m", 7.150), new("30 m", 10.125), new("20 m", 14.175),
        new("17 m", 18.118), new("15 m", 21.225), new("12 m", 24.940), new("10 m", 28.850), new("6 m", 50.313),
    ];
}

/// One ten second carrier at one power setting. Volts are the ones that matter under load.
public record StepResult(string Band, double Mhz, int Setting, string Outcome, string Detail,
    double? Forward = null, double? Reflected = null, double? Swr = null,
    double? IdleVolts = null, double? PaVolts = null, double? LowestVolts = null, double? PaAmps = null, double? PaTemp = null)
{
    public bool Passed => Outcome == "OK";
}

/// Runs the power test one band at a time. It never keys the transmitter unless the radio has
/// reported back the frequency, antenna and power that were asked for.
public class PowerTest
{
    public const int LowSetting = 10, HighSetting = 100;
    public const double SwrLimit = 2.0;
    const int TimeoutMs = 20000;   // the radio's own transmit time-out, as a backstop

    readonly IRadioControl _radio;
    readonly GuiClient _client;
    readonly Dictionary<string, string> _original = new();
    string? _tunePower;
    /// SWR measured at the low setting, by band, to compare the high setting against.
    readonly Dictionary<string, double> _lowSwr = new();

    /// A rise this large during a carrier means the load is changing, most likely failing.
    public const double SwrRise = 0.3;
    /// Set when SWR rose. Nothing more will be transmitted.
    public bool Ended { get; private set; }
    const string EndedText = "The test has ended because SWR rose. Check or replace the dummy load, then start again.";

    public string Antenna { get; }
    public int Seconds { get; init; } = 10;
    /// Does everything except key the transmitter.
    public bool Practice { get; init; }

    public PowerTest(IRadioControl radio, GuiClient client, string antenna)
    {
        _radio = radio;
        _client = client;
        Antenna = antenna;
    }

    /// 500 W Aurora radios have 05 at the start of the third group of the serial number.
    public static int MaximumWatts(string serial)
    {
        var groups = serial.Split('-');
        return groups.Length >= 3 && groups[2].StartsWith("05") ? 500 : 100;
    }

    RadioState Now => _radio.State(_client.Handle);

    static bool Near(string? text, double mhz) =>
        double.TryParse(text, CultureInfo.InvariantCulture, out var v) && Math.Abs(v - mhz) < 0.0005;

    static async Task<bool> WaitAsync(Func<bool> done, int milliseconds = 3000)
    {
        for (int waited = 0; waited < milliseconds; waited += 100)
        {
            if (done()) return true;
            await Task.Delay(100);
        }
        return done();
    }

    /// The radio does not report a change back to the program that made it, so ask for the
    /// current settings, and keep asking until they are as expected.
    async Task<bool> ConfirmAsync(Func<bool> done, int milliseconds = 3000)
    {
        for (int waited = 0; waited < milliseconds; waited += 500)
        {
            await _radio.SendAsync("sub tx all");
            await _radio.SendAsync("sub slice all");
            if (await WaitAsync(done, 500)) return true;
        }
        return false;
    }

    /// Joins the operator's SmartSDR session, which is needed to control transmit.
    public async Task<string?> BindAsync()
    {
        await _radio.SendAsync($"client bind client_id={_client.ClientId}");
        return await ConfirmAsync(() => Now.TxSlice != null && Now.Transmit.ContainsKey("tunepower")) ? null
            : "SmartSDR has no transmit slice. Open a slice, click its TX button, then try again.";
    }

    /// Moves to a band without transmitting. Returns why it could not, or null.
    public async Task<string?> PrepareAsync(double mhz)
    {
        if (Ended) return EndedText;
        var now = Now;
        if (now.Transmitting) return "The radio is transmitting. Stop it first.";
        if (now.TxSliceNumber is not { } slice || now.TxSlice == null) return "There is no transmit slice.";

        if (_original.Count == 0)
        {
            _original["slice"] = slice;
            _original["frequency"] = now.TxSlice.GetValueOrDefault("RF_frequency", "");
            _original["antenna"] = now.TxSlice.GetValueOrDefault("txant", "");
            _original["timeout"] = now.InterlockTimeout;
        }

        string f = mhz.ToString("0.000000", CultureInfo.InvariantCulture);
        await _radio.SendAsync($"slice tune {slice} {f}");
        await _radio.SendAsync($"slice set {slice} txant={Antenna}");
        await _radio.SendAsync("atu bypass");   // the tuner would hide a bad load
        await _radio.SendAsync("transmit set tune_mode=single_tone");

        if (!await ConfirmAsync(() => Near(Now.TxSlice?.GetValueOrDefault("RF_frequency"), mhz)))
            return "The radio did not move to that frequency. Is the slice locked?";
        if (!await ConfirmAsync(() => Now.TxSlice?.GetValueOrDefault("txant") == Antenna))
            return $"The radio did not select {Antenna} for transmit.";
        if (!Practice && !await ConfirmAsync(() => Blocked(Now) == null))
            return $"The radio is not allowing transmit: {Blocked(Now)}. Check TX inhibit in SmartSDR.";
        return null;
    }

    static string? Blocked(RadioState s) =>
        s.Interlock == "NOT_READY" ? $"NOT_READY {s.Reason}".Trim()
        : s.Transmit.GetValueOrDefault("inhibit") == "1" ? "transmit inhibit is on" : null;

    /// Sends a carrier at one setting and measures it. Cancelling stops the transmitter.
    public async Task<StepResult> RunAsync(TestBand band, double mhz, int setting,
        IProgress<(RadioState State, double SecondsLeft)>? progress, CancellationToken stop)
    {
        StepResult Result(string outcome, string detail) => new(band.Name, mhz, setting, outcome, detail);

        if (Ended) return Result("NOT RUN", EndedText);

        // Tune power is remembered per band, so note it after the band change, to put it back.
        _tunePower ??= Now.Transmit.GetValueOrDefault("tunepower", "");
        await _radio.SendAsync($"transmit set tunepower={setting}");
        await _radio.SendAsync($"interlock timeout={TimeoutMs}");

        string wanted = setting.ToString(CultureInfo.InvariantCulture);
        if (!await ConfirmAsync(() => Now.Transmit.GetValueOrDefault("tunepower") == wanted))
            return Result("NOT RUN", $"The radio did not accept tune power {setting}.");

        string? Wrong(RadioState s) =>
            s.TxSlice?.GetValueOrDefault("txant") != Antenna ? $"transmit antenna is not {Antenna}"
            : !Near(s.TxSlice?.GetValueOrDefault("RF_frequency"), mhz) ? "frequency changed"
            : s.Transmit.GetValueOrDefault("tunepower") != wanted ? "tune power changed" : null;

        var before = Now;
        if (Wrong(before) is { } problem) return Result("NOT RUN", $"Not transmitted: {problem}.");
        if (before.Transmitting) return Result("NOT RUN", "The radio was already transmitting.");
        if (stop.IsCancellationRequested) return Result("STOPPED", "Stopped by the operator.");
        if (!Practice && Blocked(before) is { } blocked) return Result("NOT RUN", $"Transmit is not allowed: {blocked}.");
        if (Practice) return Result("PRACTICE", "Set up correctly. Nothing was transmitted.");

        var started = DateTime.UtcNow;
        var samples = new List<RadioState>();
        string outcome = "OK", detail = "";
        try
        {
            await _radio.SendAsync("transmit tune on");
            if (!await WaitAsync(() => Now.Interlock == "TRANSMITTING" || Now.Interlock == "TX_FAULT" || stop.IsCancellationRequested))
                return Result("NOT RUN", $"The radio did not start transmitting ({Now.Interlock} {Now.Reason}).");

            var clock = System.Diagnostics.Stopwatch.StartNew();
            long packets = Now.MeterPackets;
            double packetsAt = 0;
            int highSwr = 0, rising = 0;
            var firstSwr = new List<double>();
            double? usualSwr = setting == HighSetting && _lowSwr.TryGetValue(band.Name, out var low) ? low : null;
            while (clock.Elapsed.TotalSeconds < Seconds)
            {
                await Task.Delay(100, CancellationToken.None);
                var s = Now;
                double at = clock.Elapsed.TotalSeconds;
                progress?.Report((s, Math.Max(0, Seconds - at)));
                if (s.MeterPackets != packets) (packets, packetsAt) = (s.MeterPackets, at);
                highSwr = s.Swr >= SwrLimit && s.Forward >= 1 ? highSwr + 1 : 0;
                // Compare with this band at low power, or else with the start of this carrier.
                if (at >= 0.5 && s.Forward >= 1 && s.Swr is { } swr)
                {
                    if (firstSwr.Count < 5) firstSwr.Add(swr);
                    double? basis = usualSwr ?? (firstSwr.Count == 5 ? Median(firstSwr.Select(v => (double?)v)) : null);
                    rising = basis is { } b && swr - b >= SwrRise - 0.001 ? rising + 1 : 0;
                    if (rising >= 3) usualSwr = basis;
                }

                if (stop.IsCancellationRequested) (outcome, detail) = ("STOPPED", "Stopped by the operator.");
                else if (s.Interlock == "TX_FAULT" || s.Reason.Contains("FAULT")) (outcome, detail) = ("FAULT", $"Radio fault: {s.Reason}");
                else if (rising >= 3)
                {
                    Ended = true;
                    (outcome, detail) = ("SWR RISING", string.Create(CultureInfo.InvariantCulture,
                        $"SWR rose from {usualSwr:0.00} to {s.Swr:0.00}. The dummy load may be failing, so the test was ended."));
                }
                else if (highSwr >= 3) (outcome, detail) = ("HIGH SWR", string.Create(CultureInfo.InvariantCulture, $"SWR {s.Swr:0.00}, so the test was stopped. Check the dummy load."));
                else if (at - packetsAt > 1.5) (outcome, detail) = ("NO METERS", "Meter data stopped, so the power could not be watched.");
                else if (!s.Transmitting) (outcome, detail) = ("INTERRUPTED", "Transmit ended early.");
                else if (Wrong(s) is { } changed) (outcome, detail) = ("INTERRUPTED", $"Stopped because the {changed}.");
                if (outcome != "OK") break;
                if (at >= 1) samples.Add(s);   // skip the first second while power settles
            }
        }
        finally
        {
            if (!await StopAsync())
                (outcome, detail) = ("STILL TRANSMITTING", "The radio did not stop. Stop it at the radio or in SmartSDR now.");
        }

        // The radio's own messages explain a fault better than the interlock does.
        var messages = _radio.ProblemsSince(started);
        if (outcome != "OK" && messages.Count > 0) detail += " " + string.Join("; ", messages.Distinct().Take(3));
        if (outcome == "OK" && samples.Count == 0) (outcome, detail) = ("NO METERS", "No readings were received.");

        double? Typical(Func<RadioState, double?> pick) => Median(samples.Select(pick));
        if (setting == LowSetting && outcome == "OK" && Typical(s => s.Swr) is { } quiet) _lowSwr[band.Name] = quiet;
        var volts = samples.Select(s => s.PaVolts).OfType<double>().ToList();
        return new StepResult(band.Name, mhz, setting, outcome, detail.Trim(),
            Typical(s => s.Forward), Typical(s => s.Reflected), Typical(s => s.Swr),
            before.PaVolts, Typical(s => s.PaVolts), volts.Count > 0 ? volts.Min() : null,
            Typical(s => s.PaAmps), samples.Select(s => s.PaTemp).Max());
    }

    /// Turns the carrier off and makes sure it went off. Returns false if it did not.
    public async Task<bool> StopAsync()
    {
        foreach (string command in new[] { "transmit tune off", "transmit tune 0", "xmit 0" })
        {
            try { await _radio.SendAsync(command); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException) { return false; }
            if (await WaitAsync(() => !Now.Transmitting, 1500)) return true;
        }
        return false;
    }

    /// Puts the band's tune power back. Call while still on the band, so that a high test
    /// setting is never left behind for the next press of TUNE.
    public async Task RestoreTunePowerAsync()
    {
        if (_tunePower == null || Now.Transmitting) return;
        string power = _tunePower == "" ? LowSetting.ToString(CultureInfo.InvariantCulture) : _tunePower;
        await _radio.SendAsync($"transmit set tunepower={power}");
        await ConfirmAsync(() => Now.Transmit.GetValueOrDefault("tunepower") == power, 1500);
        _tunePower = null;
    }

    /// Puts back the frequency, antenna and time-out found at the start. The antenna tuner
    /// is left bypassed.
    public async Task RestoreAsync()
    {
        if (_original.Count == 0 || Now.Transmitting) return;
        await RestoreTunePowerAsync();
        string slice = _original["slice"];
        if (_original["frequency"] != "") await _radio.SendAsync($"slice tune {slice} {_original["frequency"]}");
        if (_original["antenna"] != "") await _radio.SendAsync($"slice set {slice} txant={_original["antenna"]}");
        if (_original["timeout"] != "") await _radio.SendAsync($"interlock timeout={_original["timeout"]}");
        _original.Clear();
    }

    static double? Median(IEnumerable<double?> values)
    {
        var sorted = values.OfType<double>().Order().ToList();
        if (sorted.Count == 0) return null;
        int middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}

public record TestReportDetails(string Ticket, string Antenna, int LoadWatts, int MaximumWatts, double LowVolts, bool Practice);

/// The plain text the user pastes into a support ticket.
public static class TestReport
{
    public static string Write(TestReportDetails d, IReadOnlyDictionary<string, string> info, string version,
        DateTime when, IReadOnlyList<StepResult> results, IReadOnlyList<string> skipped)
    {
        string Info(string key) => info.TryGetValue(key, out var v) && v != "" ? v : "not reported";
        static string N(double? v, string format) => v?.ToString(format, CultureInfo.InvariantCulture) ?? "-";
        bool small = d.MaximumWatts == 100;

        var text = new StringBuilder();
        text.AppendLine(d.Practice ? "FLEXRADIO POWER TEST (PRACTICE RUN, NOTHING TRANSMITTED)" : "FLEXRADIO POWER TEST");
        text.AppendLine($"Support ticket: {d.Ticket}");
        text.AppendLine($"Date: {when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} (local)");
        text.AppendLine($"Callsign: {Info("callsign")}");
        text.AppendLine($"Radio name: {Info("name")}");
        text.AppendLine($"Model: {Info("model")} ({d.MaximumWatts} W class)");
        text.AppendLine($"Serial: {Info("chassis_serial")}");
        text.AppendLine($"Firmware: {Info("software_ver")}");
        text.AppendLine($"Dummy load: {d.LoadWatts} W rating, on {d.Antenna}");
        text.AppendLine($"Elenchus {version}");
        if (!small) text.AppendLine("NOTE: Aurora radio. TUNE setting 100 is 500 W, and setting 10 is about 50 W.");
        text.AppendLine();
        // Aurora has no valid PA voltage reading, so the voltage columns are left out for it.
        text.AppendLine(small
            ? "Band   MHz     Set  Fwd W  Ref W  SWR   V idle V load V min  Amps  PA C  Result"
            : "Band   MHz     Set  Fwd W  Ref W  SWR   Amps  PA C  Result");
        foreach (var r in results)
            text.AppendLine(small
                ? string.Format(CultureInfo.InvariantCulture,
                    "{0,-6} {1,-7:0.000} {2,3}  {3,5}  {4,5}  {5,-5} {6,-6} {7,-6} {8,-6} {9,-5} {10,-5} {11}",
                    r.Band, r.Mhz, r.Setting, N(r.Forward, "0.0"), N(r.Reflected, "0.00"), N(r.Swr, "0.00"),
                    N(r.IdleVolts, "0.00"), N(r.PaVolts, "0.00"), N(r.LowestVolts, "0.00"), N(r.PaAmps, "0.0"), N(r.PaTemp, "0"), r.Outcome)
                : string.Format(CultureInfo.InvariantCulture,
                    "{0,-6} {1,-7:0.000} {2,3}  {3,5}  {4,5}  {5,-5} {6,-5} {7,-5} {8}",
                    r.Band, r.Mhz, r.Setting, N(r.Forward, "0.0"), N(r.Reflected, "0.00"), N(r.Swr, "0.00"),
                    N(r.PaAmps, "0.0"), N(r.PaTemp, "0"), r.Outcome));

        var notes = results.Where(r => !r.Passed && r.Detail != "").Select(r => $"{r.Band} at {r.Setting}: {r.Detail}").ToList();
        if (small)
            notes.AddRange(results.Where(r => r.LowestVolts < d.LowVolts)
                .Select(r => string.Create(CultureInfo.InvariantCulture,
                    $"{r.Band} at {r.Setting}: LOW DC VOLTAGE under load, {r.LowestVolts:0.00} V (flagged below {d.LowVolts:0.0} V)")));
        if (notes.Count > 0) text.AppendLine().AppendLine("Notes:").AppendLine(string.Join(Environment.NewLine, notes));
        if (skipped.Count > 0) text.AppendLine().AppendLine($"Skipped bands: {string.Join(", ", skipped)}");
        var tested = results.Select(r => r.Band).Concat(skipped).ToHashSet();
        var missing = TestBand.All.Select(b => b.Name).Where(n => !tested.Contains(n)).ToList();
        if (missing.Count > 0) text.AppendLine($"Not tested: {string.Join(", ", missing)}");
        return text.ToString();
    }
}
