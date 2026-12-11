using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Elenchus;

/// Sequence is the entry number shown to the user. About lists the entries a note refers to.
public record EventEntry(long Sequence, DateTime Time, string Severity, string Text, IReadOnlyList<long>? About = null);

public class KnownCodes
{
    public double SwrAlarm { get; set; } = 2.5;
    public Dictionary<string, string> Messages { get; set; } = new();
    public Dictionary<string, string> InterlockStates { get; set; } = new();
    public Dictionary<string, string> InterlockReasons { get; set; } = new();

    /// Why the dictionary next to the program could not be used, if it could not.
    [JsonIgnore]
    public string? Problem { get; private set; }

    /// Reads dictionary.json next to the program. If it is missing, or a hand edit has broken
    /// it, the copy built into the program is used instead.
    public static KnownCodes Load() => Load(Path.Combine(AppContext.BaseDirectory, "dictionary.json"));

    public static KnownCodes Load(string path)
    {
        string? problem = null;
        if (File.Exists(path))
        {
            try
            {
                using var file = File.OpenRead(path);
                return Read(file);
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                problem = e.Message;
            }
        }
        using var builtIn = typeof(KnownCodes).Assembly.GetManifestResourceStream("dictionary.json")!;
        var codes = Read(builtIn);
        codes.Problem = problem;
        return codes;
    }

    static KnownCodes Read(Stream stream)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip
        };
        var codes = JsonSerializer.Deserialize<KnownCodes>(stream, options) ?? throw new JsonException("The file is empty.");
        if (codes.Messages == null || codes.InterlockStates == null || codes.InterlockReasons == null)
            throw new JsonException("A section is set to null.");
        return codes;
    }
}

/// Writes the session files and holds the rolling pre-event buffer.
public sealed class Recorder : IDisposable
{
    static readonly TimeSpan Before = TimeSpan.FromSeconds(30), After = TimeSpan.FromSeconds(30);

    readonly string _dir;
    readonly StreamWriter _traffic, _events, _meters, _defs;
    readonly Queue<(DateTime At, string Line)> _ring = new();
    StreamWriter? _capture;
    DateTime _captureUntil;
    int _captures;

    public List<EventEntry> Events { get; } = new();
    long _sequence;

    public Recorder(string dir)
    {
        _dir = dir;
        Directory.CreateDirectory(dir);
        StreamWriter Open(string name) => new(Path.Combine(dir, name)) { AutoFlush = true };
        _traffic = Open("traffic.log");
        _events = Open("events.log");
        _meters = Open("meters.csv");
        _defs = Open("meter-definitions.csv");
        _meters.WriteLine("time,tx_state,meter,unit,last,min,max,samples");
        _defs.WriteLine("time,id,source,num,name,unit,low,high,description");
    }

    static string Stamp(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
    static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    void Buffer(DateTime now, string line)
    {
        _ring.Enqueue((now, line));
        while (_ring.Count > 0 && now - _ring.Peek().At > Before) _ring.Dequeue();
        if (_capture == null) return;
        _capture.WriteLine(line);
        if (now >= _captureUntil) { _capture.Dispose(); _capture = null; }
    }

    public void Traffic(string direction, string line)
    {
        var now = DateTime.UtcNow;
        string entry = $"{Stamp(now)} {direction} {line}";
        _traffic.WriteLine(entry);
        Buffer(now, entry);
    }

    public void Sample(MeterDef def, short raw, double value)
    {
        var now = DateTime.UtcNow;
        Buffer(now, string.Create(CultureInfo.InvariantCulture, $"{Stamp(now)} METER {def.Key} {value:0.###} {def.Unit} raw={raw}"));
    }

    public void Definition(MeterDef d) => _defs.WriteLine(string.Join(",",
        Stamp(DateTime.UtcNow), d.Id, Csv(d.Source), Csv(d.Num), Csv(d.Name), Csv(d.Unit), Csv(d.Low), Csv(d.High), Csv(d.Description)));

    public void Summary(string txState, MeterDef d, double last, double min, double max, int n) =>
        _meters.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{Stamp(DateTime.UtcNow)},{txState},{Csv(d.Key)},{d.Unit},{last:0.###},{min:0.###},{max:0.###},{n}"));

    /// Logs an event. When capture is true, saves the 30 s before and after it.
    public void Event(string severity, string text, bool capture, IReadOnlyList<long>? about = null)
    {
        var now = DateTime.UtcNow;
        long number = ++_sequence;
        string entry = $"{Stamp(now)} #{number} [{severity.ToUpperInvariant()}] {text}";
        _events.WriteLine(entry);
        Events.Add(new EventEntry(number, now.ToLocalTime(), severity, text, about));
        if (Events.Count > 500) Events.RemoveAt(0);
        if (capture)
        {
            if (_capture == null)
            {
                _capture = new StreamWriter(Path.Combine(_dir, $"capture-{++_captures:000}.log")) { AutoFlush = true };
                foreach (var (_, line) in _ring) _capture.WriteLine(line);
            }
            _captureUntil = now + After;
        }
        Buffer(now, "EVENT " + entry);
    }

    public void Dispose()
    {
        _capture?.Dispose(); _traffic.Dispose(); _events.Dispose(); _meters.Dispose(); _defs.Dispose();
    }
}
