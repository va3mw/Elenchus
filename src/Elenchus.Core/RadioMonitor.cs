using System.Buffers.Binary;
using System.Globalization;

namespace Elenchus;

/// Interprets radio traffic. All entry points lock, because TCP, UDP and UI run on separate tasks.
public class RadioMonitor
{
    class Reading { public double Last, Min, Max, Low, High; public int Count; public bool Seen; }

    readonly object _gate = new();
    readonly KnownCodes _known;
    readonly Recorder _rec;
    readonly Dictionary<int, MeterDef> _defs = new();
    readonly Dictionary<int, Reading> _readings = new();
    readonly HashSet<string> _unknown = new();
    readonly Findings _findings;
    string _interlock = "", _reason = "";
    bool _swrHigh;
    short _paStatus;
    readonly Queue<HistoryPoint> _history = new();
    bool _txSinceTick;
    double? _peakForward, _peakReflected;   // dBm, since the last history point
    long _micClipAt;                        // Environment.TickCount64 of the last mic peak above 0 dBFS
    bool _micOverInTx;                      // the mic peak went over 0 dBFS during this transmission
    readonly Dictionary<string, string> _atu = new();
    string _atuLogged = "";
    readonly Dictionary<string, Dictionary<string, string>> _slices = new();
    string _txAntenna = "";
    readonly Dictionary<string, string> _transmit = new();
    readonly Dictionary<string, string> _info = new();
    readonly Dictionary<string, GuiClient> _clients = new();
    string _interlockTimeout = "";
    readonly PowerWatch _watch = new();
    string _txUsedAntenna = "", _txUsedMode = "", _txUsedFreq = "", _alarmSinceTick = "";
    bool _onAir;
    string _txSource = "";
    long _txStarted;
    readonly Dictionary<string, double> _txWorst = new();

    /// A Power Genius XL or Tuner Genius XL (or another amplifier) that the radio reports. The radio
    /// relays its readings as meters from source AMP, told apart by the device handle.
    sealed class Device { public string Kind = "", Model = "", Serial = "", State = ""; }
    readonly Dictionary<uint, Device> _devices = new();

    readonly InternetFlags _internet = new();
    string _internetLogged = "", _internetPending = "";
    int _internetSteady;

    public long MeterPackets { get; private set; }

    public RadioMonitor(KnownCodes known, Recorder rec, Findings? findings = null)
    {
        _known = known;
        _rec = rec;
        _findings = findings ?? new Findings();
    }

    public void Line(string line)
    {
        lock (_gate)
        {
            _rec.Traffic("<", line);
            if (line.Length < 2) return;
            switch (line[0])
            {
                case 'V' or 'H': break;   // protocol version and our handle
                case 'M': Message(line[1..]); break;
                case 'S': Status(line[1..]); break;
                case 'R': Reply(line[1..]); break;
                default: Unknown("line type", line[..1], line); break;
            }
        }
    }

    void Unknown(string kind, string value, string context)
    {
        _findings.Add(kind, value, context);
        if (_unknown.Add(kind + "|" + value))
            _rec.Event("new", $"Unrecognized {kind} '{value}': {context}", capture: true);
    }

    void Message(string body)
    {
        int bar = body.IndexOf('|');
        if (bar < 0 || !Protocol.TryHex(body[..bar], out uint code)) { Unknown("message format", body, body); return; }
        string key = $"0x{code:X8}", text = body[(bar + 1)..], severity = Protocol.Severity(code);
        bool known = _known.Messages.Keys.Any(k => Protocol.TryHex(k, out var v) && v == code);
        if (!known) _findings.Add("message code", key, text);
        _rec.Event(severity, $"{key} {text}{(known ? "" : " (not in dictionary)")}", capture: severity != "info" || !known);
    }

    void Reply(string body)
    {
        var parts = body.Split('|', 3);
        if (parts.Length < 2) return;
        if (parts.Length > 2) _findings.Radio(parts[2]);
        if (parts.Length > 2 && parts[2].Contains("chassis_serial=")) ReadInfo(parts[2]);
        if (!Protocol.TryHex(parts[1], out uint code)) return;
        if (code >> 28 == 1) return;
        if (code != 0)
            _rec.Event("reply", $"Command {parts[0]} returned 0x{code:X8} {(parts.Length > 2 ? parts[2] : "")}", capture: false);
        else if (parts.Length > 2 && parts[2].Contains(".nam="))
            AddMeters(parts[2]);
    }

    void Status(string body)
    {
        int bar = body.IndexOf('|');
        if (bar < 0) return;
        string status = body[(bar + 1)..];
        if (status.StartsWith("meter ")) Meter(status[6..]);
        else if (status.StartsWith("interlock ")) Interlock(status);
        else if (status.StartsWith("atu ")) Atu(status);
        else if (status.StartsWith("wan ")) _internet.Status(status);
        else if (status.StartsWith("amplifier ")) Amplifier(status);
        else if (status.StartsWith("slice ")) Slice(status);
        else if (status.StartsWith("client ")) Client(status);
        // "transmit band N" is the stored setting for some other band, not what is in force now.
        else if (status.StartsWith("transmit ") && !status.StartsWith("transmit band "))
        {
            foreach (var (key, value) in Protocol.KeyValues(status)) _transmit[key] = value;
            _txAntenna = _transmit.GetValueOrDefault("tx_antenna", _txAntenna);
        }
    }

    static uint? HandleOf(string text)
    {
        text = text.Trim();
        bool ok = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? uint.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint handle)
            : uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out handle);
        return ok && handle != 0 ? handle : null;
    }

    /// "amplifier 0x7BFE73CC ip=... model=PowerGeniusXL serial_num=... ant=... state=IDLE"
    void Amplifier(string status)
    {
        var parts = status.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || HandleOf(parts[1]) is not { } handle) return;
        if (status.TrimEnd().EndsWith("removed"))
        {
            if (_devices.Remove(handle, out var gone)) _rec.Event("info", $"{(gone.Kind == "" ? "Amplifier" : gone.Kind)} removed", capture: false);
            return;
        }
        var values = Protocol.KeyValues(status);
        bool isNew = !_devices.TryGetValue(handle, out var device);
        if (isNew) _devices[handle] = device = new Device();
        if (values.TryGetValue("model", out var model))
        {
            device!.Model = model;
            device.Kind = model switch { "PowerGeniusXL" => "PGXL", "TunerGeniusXL" => "TGXL", _ => model };
        }
        if (values.TryGetValue("serial_num", out var serial)) device!.Serial = serial;
        if (values.TryGetValue("state", out var state)) device!.State = state;
        if (isNew)
            _rec.Event("info", $"{(device!.Kind == "" ? "Amplifier" : device.Kind)} reported by the radio{(device.Serial == "" ? "" : ", serial " + device.Serial)}", capture: false);
    }

    /// The reading of one named meter of one device, with its definition.
    (MeterDef Def, double Value)? DeviceMeter(uint handle, string name)
    {
        foreach (var def in _defs.Values)
            if (def.Source == "AMP" && def.Name == name && HandleOf(def.Num) == handle
                && _readings.TryGetValue(def.Id, out var r) && r.Seen)
                return (def, r.Last);
        return null;
    }

    static double WattsFromDbm(double dbm) => Math.Pow(10, (dbm - 30) / 10);

    /// The meters are return loss in dB. Zero reflection is infinite return loss, so cap SWR at 99.9.
    static double SwrFromReturnLoss(double returnLoss)
    {
        double rho = Math.Pow(10, -Math.Abs(returnLoss) / 20);
        return rho < 0.999 ? (1 + rho) / (1 - rho) : 99.9;
    }

    /// An external amplifier or tuner, as last read from the radio's relayed meters.
    public record ExternalReading(string Kind, string State, double? Watts, double? Swr, double? DriveWatts, double? Amps, double? Celsius);

    /// Devices the radio reports, the Power Genius XL first. Power at or below the meter's own floor is 0 W.
    public List<ExternalReading> External()
    {
        lock (_gate)
        {
            return _devices.OrderBy(d => d.Value.Kind == "PGXL" ? 0 : d.Value.Kind == "TGXL" ? 1 : 2)
                .Select(entry =>
                {
                    uint handle = entry.Key;
                    double? Power(string name) => DeviceMeter(handle, name) is { } m
                        ? m.Value <= (double.TryParse(m.Def.Low, NumberStyles.Float, CultureInfo.InvariantCulture, out var floor) ? floor : 30) + 0.05
                            ? 0 : WattsFromDbm(m.Value)
                        : null;
                    return new ExternalReading(entry.Value.Kind == "" ? "Amp" : entry.Value.Kind, entry.Value.State,
                        Power("FWD"),
                        DeviceMeter(handle, "RL") is { } rl ? SwrFromReturnLoss(rl.Value) : null,
                        Power("DRV"),
                        DeviceMeter(handle, "ID") is { } id ? id.Value : null,
                        DeviceMeter(handle, "TEMP") is { } t ? Temperature.Celsius(t.Value, t.Def.Unit) : null);
                }).ToList();
        }
    }

    /// Records the worst value of each external device meter seen during a transmission.
    void TrackDevice(MeterDef def, double value)
    {
        if (!_onAir || def.Name is not ("FWD" or "RL" or "DRV" or "ID" or "TEMP")) return;
        if (!_txWorst.TryGetValue(def.Key, out var worst)) _txWorst[def.Key] = value;
        else _txWorst[def.Key] = def.Name == "RL" ? Math.Min(worst, value) : Math.Max(worst, value);   // least return loss is the worst SWR
    }

    /// "PGXL peak power 480.0 W, max SWR 1.12, ..." for each external device, for the transmit summary.
    IEnumerable<string> DeviceSummaries()
    {
        foreach (var (handle, device) in _devices.OrderBy(d => d.Value.Kind == "PGXL" ? 0 : d.Value.Kind == "TGXL" ? 1 : 2))
        {
            // Slow meters (current, temperature) may not report during a short transmission: use the last reading.
            double? Worst(string name, bool fallback)
            {
                foreach (var def in _defs.Values)
                    if (def.Source == "AMP" && def.Name == name && HandleOf(def.Num) == handle)
                    {
                        if (_txWorst.TryGetValue(def.Key, out var worst)) return worst;
                        return fallback && _readings.TryGetValue(def.Id, out var r) && r.Seen ? r.Last : null;
                    }
                return null;
            }
            var items = new List<string>();
            if (Worst("FWD", false) is { } fwd) items.Add(string.Create(CultureInfo.InvariantCulture, $"peak power {(fwd <= 30.05 ? 0 : WattsFromDbm(fwd)):0.0} W"));
            if (Worst("RL", false) is { } rl) items.Add(string.Create(CultureInfo.InvariantCulture, $"max SWR {SwrFromReturnLoss(rl):0.00}"));
            if (Worst("DRV", false) is { } drive) items.Add(string.Create(CultureInfo.InvariantCulture, $"max drive {WattsFromDbm(drive):0.0} W"));
            if (Worst("ID", true) is { } amps) items.Add(string.Create(CultureInfo.InvariantCulture, $"max Id {amps:0.0} A"));
            if (Worst("TEMP", true) is { } temp)
                items.Add(string.Create(CultureInfo.InvariantCulture, $"max temp {Temperature.Chosen(Temperature.Celsius(temp, DeviceMeter(handle, "TEMP")?.Def.Unit ?? "degC")):0.0} {Temperature.Letter}"));
            if (items.Count > 0) yield return $"{(device.Kind == "" ? "Amp" : device.Kind)} {string.Join(", ", items)}";
        }
    }

    void Meter(string text)
    {
        if (text.TrimEnd().EndsWith("removed"))
        {
            if (int.TryParse(text.Split(' ')[0], out int id)) { _defs.Remove(id); _readings.Remove(id); }
        }
        else AddMeters(text);
    }

    void AddMeters(string text)
    {
        foreach (var d in Protocol.MeterDefs(text))
        {
            if (_defs.TryGetValue(d.Id, out var old) && old == d) continue;
            _defs[d.Id] = d;
            _readings.Remove(d.Id);
            _rec.Definition(d);
        }
    }

    void Interlock(string status)
    {
        var kv = Protocol.KeyValues(status);
        if (kv.TryGetValue("timeout", out var timeout)) _interlockTimeout = timeout;
        if (!kv.TryGetValue("state", out var state)) return;
        string reason = kv.GetValueOrDefault("reason", "");
        // Log each transmission, so there is a numbered entry to attach a note to.
        if (state == "TRANSMITTING" && !_onAir)
        {
            _onAir = true;
            _txSinceTick = true;
            _txSource = kv.GetValueOrDefault("source", "");
            _txStarted = Environment.TickCount64;
            _txWorst.Clear();
            _micOverInTx = false;
            string client = kv.GetValueOrDefault("tx_client_handle", "");
            string antennaUsed = _txUsedAntenna = TxAntenna(client);
            _txUsedMode = TxMode(client);
            _txUsedFreq = TxFrequency(client);
            _rec.Event("info", $"Transmit started{(_txSource == "" ? "" : ", source " + _txSource)}, antenna {antennaUsed}, {_txUsedFreq}, mode {_txUsedMode}", capture: false);
        }
        else if (_onAir && state is not ("TRANSMITTING" or "PTT_REQUESTED"))
        {
            _onAir = false;
            _rec.Event("info", TxSummary(), capture: false);
            CheckPower();
        }
        if (state == _interlock && reason == _reason) return;
        (_interlock, _reason) = (state, reason);

        string severity = "info";
        if (_known.InterlockStates.TryGetValue(state, out var stateSeverity)) severity = stateSeverity;
        else Unknown("interlock state", state, status);

        if (reason != "")
        {
            var match = _known.InterlockReasons.FirstOrDefault(k => k.Key.EndsWith(':') ? reason.StartsWith(k.Key) : reason == k.Key);
            if (match.Key == null) Unknown("interlock reason", reason, status);
            else if (Rank(match.Value) > Rank(severity)) severity = match.Value;
        }
        if (severity != "info")
            _rec.Event(severity, $"Interlock {state}{(reason == "" ? "" : ", reason " + reason)}", capture: true);
    }

    /// Gives the power watch one forward and reflected reading, with the settings in force.
    void WatchPower()
    {
        if (_atu.GetValueOrDefault("status") == "TUNE_IN_PROGRESS") { _watch.Discard(); return; }
        if (Latest("FWDPWR") is not { } forward || Latest("REFPWR") is not { } reflected) return;

        string Setting(string key) => _transmit.GetValueOrDefault(key, "");
        bool tune = Setting("tune") == "1";
        int frequency = double.TryParse(Setting("freq"), CultureInfo.InvariantCulture, out var mhz) ? (int)Math.Round(mhz * 100) : 0;
        var settings = new TxSettings(_txUsedAntenna, Setting("tx_slice_mode"), tune, frequency,
            Setting(tune ? "tunepower" : "rfpower"), Setting("max_power_level"),
            $"{_atu.GetValueOrDefault("status")} {_atu.GetValueOrDefault("using_mem")}");

        static double Watts(double dbm) => Math.Pow(10, (dbm - 30) / 10);
        _watch.Sample(settings, Watts(forward), Watts(reflected), Latest("POST_P"));
    }

    void CheckPower()
    {
        var result = _watch.EndTransmission();
        if (result.Note != null) _rec.Event("info", result.Note, capture: false);
        if (result.Forward != null) _rec.Event("alarm", result.Forward, capture: true);
        if (result.Reflected != null) _rec.Event("alarm", result.Reflected, capture: true);
        string marks = (result.Forward != null ? "F" : "") + (result.Reflected != null ? "R" : "");
        if (marks != "") _alarmSinceTick += marks;
    }

    /// The mic peak is over 0 dBFS, so the audio is clipping. Each episode (readings over 0 more than
    /// five seconds apart) is an alarm entry that saves the 30 seconds either side, and a flag on the graph.
    void MicOverdrive(double peak)
    {
        long now = Environment.TickCount64;
        if (_micClipAt == 0 || now - _micClipAt > 5000)
            _rec.Event("alarm", string.Create(CultureInfo.InvariantCulture,
                $"Mic overdrive: mic peak {peak:+0.0;-0.0} dBFS, over 0 dBFS, so the microphone audio is clipping. Lower the mic gain"), capture: true);
        _micClipAt = now;
        if (_onAir) _micOverInTx = true;
        if (!_alarmSinceTick.Contains('M')) _alarmSinceTick += "M";
    }

    /// Records the worst value of each health meter seen during a transmission.
    void TrackTx(string name, double value)
    {
        if (!_onAir || name is not ("FWDPWR" or "SWR" or "PATEMP" or "FPGATEMP" or "MAINFAN" or "+13.8A" or "MICPEAK")) return;
        if (!_txWorst.TryGetValue(name, out var worst)) _txWorst[name] = value;
        else _txWorst[name] = name == "+13.8A" ? Math.Min(worst, value) : Math.Max(worst, value);
    }

    string TxSummary()
    {
        string Item(string label, string name, string format, string unit = "", Func<double, double>? convert = null)
        {
            // Slow meters may not report during a short transmission, so fall back to the last reading.
            // Power and SWR never fall back: a reading from before key-down would be misleading.
            double? value = _txWorst.TryGetValue(name, out var worst) ? worst
                : name is "FWDPWR" or "SWR" ? null : Latest(name);
            if (value is not { } v) return $"{label} n/a";
            return $"{label} {(convert?.Invoke(v) ?? v).ToString(format, CultureInfo.InvariantCulture)}{unit}";
        }

        double seconds = (Environment.TickCount64 - _txStarted) / 1000.0;
        string head = string.Create(CultureInfo.InvariantCulture,
            $"Transmit ended{(_txSource == "" ? "" : ", source " + _txSource)}, {_txUsedFreq}, mode {_txUsedMode}, {seconds:0.0} s");
        bool aurora = PowerTest.MaximumWatts(_info.GetValueOrDefault("chassis_serial", "")) == 500;
        return head + ": " + string.Join(", ", new[] {
            Item("peak power", "FWDPWR", "0.0", " W", dbm => Math.Pow(10, (dbm - 30) / 10)),
            Item("max SWR", "SWR", "0.00"),
            Item("max PA temp", "PATEMP", "0.0", " " + Temperature.Letter, v => Temperature.Chosen(Celsius("PATEMP", v))),
            Item("max FPGA temp", "FPGATEMP", "0.0", " " + Temperature.Letter, v => Temperature.Chosen(Celsius("FPGATEMP", v))),
            Item("max fan", "MAINFAN", "0", " RPM"),
            Item("max mic peak", "MICPEAK", "0.0", " dBFS") + (_micOverInTx ? " (MIC OVERDRIVE)" : ""),
            aurora ? "" : Item("min PA volts", "+13.8A", "0.00", " V"),
            string.Join(", ", DeviceSummaries()),
            $"ATU {_atu.GetValueOrDefault("status", "n/a")}" }.Where(item => item != ""));
    }

    double Celsius(string name, double value) =>
        Temperature.Celsius(value, _defs.Values.FirstOrDefault(d => d.Name == name)?.Unit ?? "degC");

    double? LatestCelsius(string name) => Latest(name) is { } v ? Celsius(name, v) : null;

    double? Latest(string name)
    {
        foreach (var (id, def) in _defs)
            if (def.Name == name && _readings.TryGetValue(id, out var r) && r.Seen) return r.Last;
        return null;
    }

    /// The info reply is name=value pairs separated by commas, some values in quotes.
    void ReadInfo(string reply)
    {
        foreach (System.Text.RegularExpressions.Match pair in
                 System.Text.RegularExpressions.Regex.Matches(reply, "([A-Za-z0-9_]+)=(\"([^\"]*)\"|[^,]*)"))
            _info[pair.Groups[1].Value] = pair.Groups[3].Success ? pair.Groups[3].Value : pair.Groups[2].Value;
    }

    /// Tracks the SmartSDR and Maestro sessions, which the power test works through.
    void Client(string status)
    {
        var words = status.Split(' ');
        if (words.Length < 3) return;
        if (words[2] == "disconnected") { _clients.Remove(words[1]); return; }
        var kv = Protocol.KeyValues(status);
        if (!kv.TryGetValue("client_id", out var id) || id == "") return;
        _clients[words[1]] = new GuiClient(words[1], id, kv.GetValueOrDefault("program", ""), kv.GetValueOrDefault("station", ""));
    }

    public List<GuiClient> GuiClients() { lock (_gate) return _clients.Values.ToList(); }

    /// Aurora radios have no valid PA voltage reading, so it is left out everywhere.
    public bool IsAurora { get { lock (_gate) return PowerTest.MaximumWatts(_info.GetValueOrDefault("chassis_serial", "")) == 500; } }

    /// A snapshot for the power test. The transmit slice is the given client's.
    public RadioState State(string clientHandle)
    {
        lock (_gate)
        {
            static double? Watts(double? dbm) => dbm is not { } d ? null : d <= 0 ? 0 : Math.Pow(10, (d - 30) / 10);
            var slice = _slices.FirstOrDefault(s => s.Value.GetValueOrDefault("tx") == "1"
                && string.Equals(s.Value.GetValueOrDefault("client_handle"), clientHandle, StringComparison.OrdinalIgnoreCase));
            return new RadioState(_interlock, _reason, _atu.GetValueOrDefault("status", ""), MeterPackets,
                new Dictionary<string, string>(_transmit), new Dictionary<string, string>(_info),
                slice.Value == null ? null : new Dictionary<string, string>(slice.Value), slice.Key, _interlockTimeout,
                Watts(Latest("FWDPWR")), Watts(Latest("REFPWR")), Latest("SWR"),
                Latest("+13.8A"), Latest("+13.8B"), Latest("PACURRENT"), LatestCelsius("PATEMP"));
        }
    }

    /// Warnings and faults logged since a moment (UTC), for the test report.
    public List<string> ProblemsSince(DateTime time)
    {
        lock (_gate)
            return _rec.Events.Where(e => e.Time.ToUniversalTime() >= time && e.Severity is "warning" or "error" or "fatal")
                .Select(e => e.Text).ToList();
    }

    /// Keeps what each slice last said. The radio usually sends only the fields that changed.
    void Slice(string status)
    {
        var words = status.Split(' ', 3);
        if (words.Length < 3) return;
        var fields = Protocol.KeyValues(words[2]);
        if (fields.GetValueOrDefault("in_use") == "0") { _slices.Remove(words[1]); return; }
        if (!_slices.TryGetValue(words[1], out var slice)) _slices[words[1]] = slice = new();
        foreach (var (key, value) in fields) slice[key] = value;
    }

    /// The antenna of the transmit slice. With several clients (multiFLEX) each may have its
    /// own, so prefer the one belonging to the client that is transmitting.
    string TxAntenna(string client) =>
        TxSliceField(client, "txant") ?? (_txAntenna == "" ? "n/a" : _txAntenna);

    /// The mode (USB, CW, DIGU and so on) of the same slice.
    string TxMode(string client) =>
        TxSliceField(client, "mode") ?? _transmit.GetValueOrDefault("tx_slice_mode", "n/a");

    /// The transmit frequency, as "14.175000 MHz".
    string TxFrequency(string client)
    {
        string? text = TxSliceField(client, "RF_frequency") ?? _transmit.GetValueOrDefault("freq");
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz)
            ? mhz.ToString("0.000000", CultureInfo.InvariantCulture) + " MHz" : "frequency n/a";
    }

    string? TxSliceField(string client, string key)
    {
        var transmit = _slices.Values.Where(s => s.GetValueOrDefault("tx") == "1" && s.ContainsKey(key)).ToList();
        var slice = transmit.FirstOrDefault(s => s.GetValueOrDefault("client_handle") == client) ?? transmit.FirstOrDefault();
        return slice?[key];
    }

    /// Logs the antenna tuner state at connect and on every change.
    void Atu(string status)
    {
        // The radio sometimes leaves fields out, so merge with what it said before.
        foreach (var (key, value) in Protocol.KeyValues(status)) _atu[key] = value;
        if (!_atu.TryGetValue("status", out var state)) return;

        string Flag(string key) => _atu.GetValueOrDefault(key) switch { "1" => "yes", "0" => "no", _ => "n/a" };
        string text = $"ATU {state}, enabled {Flag("atu_enabled")}, memories {Flag("memories_enabled")}, using memory {Flag("using_mem")}";
        if (text == _atuLogged) return;
        _atuLogged = text;

        string severity = state switch
        {
            "TUNE_FAIL" or "TUNE_FAIL_BYPASS" => "warning",
            "NONE" or "TUNE_NOT_STARTED" or "TUNE_IN_PROGRESS" or "TUNE_BYPASS" or "TUNE_SUCCESSFUL"
                or "TUNE_OK" or "TUNE_ABORTED" or "TUNE_MANUAL_BYPASS" => "info",
            _ => "new"
        };
        if (severity == "new") _findings.Add("ATU status", state, status);
        _rec.Event(severity, text, capture: severity != "info");
    }

    /// A discovery broadcast from any radio. Kept only if it describes the one we are connected to:
    /// by address, or by serial number when a VPN or a relay changes the address.
    public void DiscoveryPacket(string sender, string radioAddress, IReadOnlyDictionary<string, string> packet)
    {
        lock (_gate)
        {
            string serial = _info.GetValueOrDefault("chassis_serial", "");
            if (packet.GetValueOrDefault("ip") == radioAddress || (serial != "" && packet.GetValueOrDefault("serial") == serial))
                _internet.Discovery(sender, packet, DateTime.UtcNow);
        }
    }

    /// The internet and SmartLink flags, for the main window.
    public InternetReport Internet() { lock (_gate) return _internet.Report(DateTime.UtcNow); }

    /// Logs the flags at connect and on every change, once they have held for five seconds, so
    /// that the start of a session and a brief reconnection do not fill the log.
    void LogInternet()
    {
        var report = _internet.Report(DateTime.UtcNow);
        if (report.Verdict == "WAITING") return;
        // server_retry_s counts down, so it is shown in the window but not compared here.
        string text = $"Internet flags {report.Verdict}: "
            + string.Join(", ", report.Flags.Where(f => f.Name != "server_retry_s").Select(f => $"{f.Name}={f.Value}"));
        if (text != _internetPending) { _internetPending = text; _internetSteady = 0; return; }
        if (++_internetSteady < 5 || text == _internetLogged) return;
        _internetLogged = text;
        _rec.Event(report.Wrong ? "warning" : "info", $"{text}. {report.Explanation}", capture: false);
    }

    static int Rank(string severity) => severity switch { "fatal" => 3, "error" => 2, "warning" => 1, _ => 0 };

    public void MeterPacket(ReadOnlySpan<byte> payload)
    {
        lock (_gate)
        {
            MeterPackets++;
            bool power = false;
            for (int i = 0; i + 4 <= payload.Length; i += 4)
            {
                int id = BinaryPrimitives.ReadUInt16BigEndian(payload[i..]);
                short raw = BinaryPrimitives.ReadInt16BigEndian(payload[(i + 2)..]);
                if (!_defs.TryGetValue(id, out var def)) continue;
                double value = def.Scale(raw);
                if (!_readings.TryGetValue(id, out var r)) _readings[id] = r = new Reading();
                if (r.Count == 0) r.Min = r.Max = value;
                if (!r.Seen) r.Low = r.High = value;
                r.Low = Math.Min(r.Low, value); r.High = Math.Max(r.High, value);
                r.Last = value; r.Min = Math.Min(r.Min, value); r.Max = Math.Max(r.Max, value);
                r.Count++; r.Seen = true;
                _rec.Sample(def, raw, value);
                TrackTx(def.Name, value);
                if (def.Source == "AMP") TrackDevice(def, value);
                if (def.Name == "MICPEAK" && value > 0) MicOverdrive(value);
                if (def.Name == "FWDPWR") power = true;
                if (def.Name == "FWDPWR") _peakForward = Math.Max(_peakForward ?? value, value);
                if (def.Name == "REFPWR") _peakReflected = Math.Max(_peakReflected ?? value, value);
                if (def.Unit == "SWR") CheckSwr(value);
                if (def.Name == "PASTAT") CheckPaStatus(raw);
            }
            // After the whole packet, so that forward and reflected belong together.
            if (power && _onAir) WatchPower();
        }
    }

    void CheckSwr(double swr)
    {
        if (_interlock != "TRANSMITTING") { _swrHigh = false; return; }
        if (!_swrHigh && swr >= _known.SwrAlarm)
        {
            _swrHigh = true;
            _rec.Event("warning", string.Create(CultureInfo.InvariantCulture, $"High SWR {swr:0.00} (alarm at {_known.SwrAlarm:0.0})"), capture: true);
        }
    }

    /// PA fault status bits (a uint8). Several can be set at once.
    static readonly (int Bit, string Meaning)[] PaBits =
    [
        (0x01, "Overcurrent, a hardware fault: the PA current went over its hardware limit"),
        (0x02, "Load resistance fault"),
        (0x04, "SWR fault"),
        (0x08, "Temperature fault"),
        (0x10, "Modulator fault"),
        (0x20, "Return loss fault"),
        (0x40, "Load R fault"),
        (0x80, "QSK timeout")
    ];

    void CheckPaStatus(short raw)
    {
        if (raw == _paStatus) return;
        _paStatus = raw;
        if (raw == 0) return;
        var meanings = new List<string>();
        int unknown = (ushort)raw;
        foreach (var (bit, meaning) in PaBits)
            if ((unknown & bit) != 0) { meanings.Add(meaning); unknown &= ~bit; }
        if (unknown != 0)
        {
            meanings.Add($"bits 0x{unknown:X2} meaning not yet known");
            _findings.Add("PA status bits", $"0x{unknown:X2}", "meaning not yet known");
        }
        _rec.Event("warning", $"PA fault status bits 0x{(ushort)raw:X2}: {string.Join("; ", meanings)}", capture: true);
    }

    /// An operator's comment. Captured like a marker so the surrounding data is kept.
    public void UserNote(string text, IReadOnlyList<long>? about = null)
    {
        lock (_gate) _rec.Event("note", NoteText(text, about), capture: true, about);
    }

    public static string NoteText(string text, IReadOnlyList<long>? about) =>
        about is { Count: > 0 } ? $"(on {string.Join(", ", about.Select(n => "#" + n))}) {text}" : text;

    public void Mark() { lock (_gate) _rec.Event("mark", "Operator marker", capture: true); }
    public void Note(string text) { lock (_gate) _rec.Event("info", text, capture: false); }
    public void Sent(string line) { lock (_gate) _rec.Traffic(">", line); }

    /// The last hour of power, mic level, fan and temperature (Celsius) readings, one per second.
    public List<HistoryPoint> History() { lock (_gate) return _history.ToList(); }

    void Remember()
    {
        // Power is the peak within the second, so that short transmissions still show.
        static double? Watts(double? dbm) => dbm is not { } d ? null : d <= 0 ? 0 : Math.Pow(10, (d - 30) / 10);
        var point = new HistoryPoint(DateTime.Now, Latest("MAINFAN"), LatestCelsius("FPGATEMP"), LatestCelsius("PATEMP"),
            Watts(_peakForward ?? Latest("FWDPWR")), Watts(_peakReflected ?? Latest("REFPWR")), _onAir || _txSinceTick, _alarmSinceTick,
            Latest("MIC"), Latest("MICPEAK"));
        _alarmSinceTick = "";
        _txSinceTick = false;
        _peakForward = _peakReflected = null;
        if (point is { Fan: null, Fpga: null, Pa: null, Forward: null, Reflected: null, Mic: null, MicPeak: null }) return;
        _history.Enqueue(point);
        while (_history.Count > 3600) _history.Dequeue();
    }

    /// Once per second: record graph history and write min/max summaries, then reset the window.
    public void Tick()
    {
        lock (_gate)
        {
            Remember();
            LogInternet();
            foreach (var (id, r) in _readings)
            {
                if (r.Count == 0 || !_defs.TryGetValue(id, out var d)) continue;
                _rec.Summary(_interlock, d, r.Last, r.Min, r.Max, r.Count);
                r.Count = 0;
            }
        }
    }

    /// True for two seconds after the mic peak went over 0 dBFS (the microphone audio is clipping).
    public bool MicClipping { get { lock (_gate) return _micClipAt != 0 && Environment.TickCount64 - _micClipAt < 2000; } }

    public string TxState { get { lock (_gate) return _interlock; } }

    public List<MeterRow> Meters()
    {
        lock (_gate)
            return _defs.Values.Select(d =>
            {
                _readings.TryGetValue(d.Id, out var r);
                bool seen = r is { Seen: true };
                return new MeterRow(d.Id, d.Name, d.Source, d.Num, d.Unit, d.Description,
                    seen ? r!.Last : null, seen ? r!.Low : null, seen ? r!.High : null);
            }).ToList();
    }

    /// Faults for the graphs, oldest first.
    public List<FaultMark> Faults() { lock (_gate) return _rec.Faults.ToList(); }

    public List<EventEntry> EventsAfter(long sequence)
    {
        lock (_gate) return _rec.Events.Where(e => e.Sequence > sequence).ToList();
    }
}

public record HistoryPoint(DateTime Time, double? Fan, double? Fpga, double? Pa, double? Forward, double? Reflected, bool Tx, string Alarm = "",
    double? Mic = null, double? MicPeak = null);

public record MeterRow(int Id, string Name, string Source, string Num, string Unit, string Description,
    double? Value, double? Min, double? Max)
{
    public bool IsKey => Unit is "Volts" or "Amps" or "RPM" or "degC" or "degF" or "SWR" or "bits"
        || Name is "FWDPWR" or "REFPWR";
}
