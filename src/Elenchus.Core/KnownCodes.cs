using System.Text.Json;
using System.Text.Json.Serialization;

namespace Elenchus;

/// An entry someone added to, or changed in, a dictionary file.
public record Addition(string Section, string Key, string Value);

/// The codes Elenchus knows, built from three layers: the list inside the program, then
/// dictionary.json, then dictionary.user.json, which updates never replace.
public class KnownCodes
{
    public const string Shipped = "dictionary.json", Users = "dictionary.user.json", Previous = "dictionary.previous.json";

    public double SwrAlarm { get; private set; } = 2.5;
    /// Percentages that raise the power alarms. Zero turns one off.
    public double PowerDropPercent { get; private set; } = 15;
    public double ReflectedRisePercent { get; private set; } = 30;
    public Dictionary<string, string> Messages { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> InterlockStates { get; } = new();
    public Dictionary<string, string> InterlockReasons { get; } = new();

    /// What the files add to the list inside the program.
    public IReadOnlyList<Addition> Additions { get; private set; } = [];

    /// Why a dictionary file could not be used, if one could not.
    public string? Problem { get; private set; }

    class Layer
    {
        public double? SwrAlarm { get; set; }
        public double? PowerDropPercent { get; set; }
        public double? ReflectedRisePercent { get; set; }
        public Dictionary<string, string>? Messages { get; set; }
        public Dictionary<string, string>? InterlockStates { get; set; }
        public Dictionary<string, string>? InterlockReasons { get; set; }

        [JsonIgnore]
        public IEnumerable<(string Section, Dictionary<string, string> Entries)> Sections =>
            new[] { ("messages", Messages), ("interlockStates", InterlockStates), ("interlockReasons", InterlockReasons) }
                .Where(s => s.Item2 != null).Select(s => (s.Item1, s.Item2!));
    }

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static KnownCodes Load() => Load(AppContext.BaseDirectory);

    /// A file that is missing, or that a hand edit has broken, is skipped.
    public static KnownCodes Load(string folder)
    {
        var codes = new KnownCodes();
        var builtIn = BuiltIn();
        codes.Apply(builtIn);

        var added = new Dictionary<(string, string), string>();
        foreach (string name in new[] { Shipped, Users })
        {
            if (Read(Path.Combine(folder, name), out string? problem) is { } layer)
            {
                codes.Apply(layer);
                foreach (var a in Compare(layer, builtIn)) added[(a.Section, a.Key)] = a.Value;
            }
            if (problem != null) codes.Problem = $"{name}: {problem}";
        }
        codes.Additions = added.Select(a => new Addition(a.Key.Item1, a.Key.Item2, a.Value)).ToList();
        return codes;
    }

    /// Creates dictionary.user.json if there is none. Anything added to a dictionary that an
    /// earlier version's update set aside is carried into it.
    public static void CreateUserFile(string folder)
    {
        string path = Path.Combine(folder, Users);
        if (File.Exists(path)) return;
        var old = Read(Path.Combine(folder, Previous), out _);
        Write(path, old == null ? new Layer() : Difference(old, BuiltIn()));
    }

    /// Before an update replaces dictionary.json, moves what was added to it into the user file.
    /// Entries already in the user file win.
    public static void KeepAdditions(string folder)
    {
        if (Read(Path.Combine(folder, Shipped), out _) is not { } shipped) return;
        var extra = Difference(shipped, BuiltIn());
        if (extra is { SwrAlarm: null, PowerDropPercent: null, ReflectedRisePercent: null } && !extra.Sections.Any(s => s.Entries.Count > 0)) return;

        string path = Path.Combine(folder, Users);
        var mine = Read(path, out string? problem);
        if (problem != null) return;   // never rewrite a file that cannot be read
        mine ??= new Layer();
        mine.SwrAlarm ??= extra.SwrAlarm;
        mine.PowerDropPercent ??= extra.PowerDropPercent;
        mine.ReflectedRisePercent ??= extra.ReflectedRisePercent;
        mine.Messages = Union(extra.Messages, mine.Messages);
        mine.InterlockStates = Union(extra.InterlockStates, mine.InterlockStates);
        mine.InterlockReasons = Union(extra.InterlockReasons, mine.InterlockReasons);
        Write(path, mine);
    }

    static Dictionary<string, string> Union(Dictionary<string, string>? first, Dictionary<string, string>? wins)
    {
        var all = new Dictionary<string, string>(first ?? new());
        foreach (var (key, value) in wins ?? new()) all[key] = value;
        return all;
    }

    static void Write(string path, Layer layer)
    {
        layer.Messages ??= new();
        layer.InterlockStates ??= new();
        layer.InterlockReasons ??= new();
        const string heading = """
            // Your own alarms. Elenchus updates never replace this file.
            // Examples of entries:
            //   "messages":         { "0x31000099": "What the code means" }
            //   "interlockStates":  { "SOME_STATE": "warning" }
            //   "interlockReasons": { "SOME_REASON": "error" }

            """;
        File.WriteAllText(path, heading + JsonSerializer.Serialize(layer, Options) + Environment.NewLine);
    }

    void Apply(Layer layer)
    {
        SwrAlarm = layer.SwrAlarm ?? SwrAlarm;
        PowerDropPercent = layer.PowerDropPercent ?? PowerDropPercent;
        ReflectedRisePercent = layer.ReflectedRisePercent ?? ReflectedRisePercent;
        foreach (var (section, entries) in layer.Sections)
        {
            var target = section switch { "messages" => Messages, "interlockStates" => InterlockStates, _ => InterlockReasons };
            foreach (var (key, value) in entries) target[key] = value;
        }
    }

    static IEnumerable<Addition> Compare(Layer layer, Layer builtIn)
    {
        var known = new KnownCodes();
        known.Apply(builtIn);
        foreach (var (section, entries) in layer.Sections)
        {
            var target = section switch { "messages" => known.Messages, "interlockStates" => known.InterlockStates, _ => known.InterlockReasons };
            foreach (var (key, value) in entries)
                if (!target.TryGetValue(key, out var same) || same != value)
                    yield return new Addition(section, key, value);
        }
    }

    static Layer Difference(Layer layer, Layer builtIn)
    {
        var added = Compare(layer, builtIn).ToList();
        Dictionary<string, string> Section(string name) => added.Where(a => a.Section == name).ToDictionary(a => a.Key, a => a.Value);
        return new Layer
        {
            SwrAlarm = layer.SwrAlarm != builtIn.SwrAlarm ? layer.SwrAlarm : null,
            PowerDropPercent = layer.PowerDropPercent != builtIn.PowerDropPercent ? layer.PowerDropPercent : null,
            ReflectedRisePercent = layer.ReflectedRisePercent != builtIn.ReflectedRisePercent ? layer.ReflectedRisePercent : null,
            Messages = Section("messages"),
            InterlockStates = Section("interlockStates"),
            InterlockReasons = Section("interlockReasons")
        };
    }

    static Layer BuiltIn()
    {
        using var stream = typeof(KnownCodes).Assembly.GetManifestResourceStream(Shipped)!;
        return JsonSerializer.Deserialize<Layer>(stream, Options)!;
    }

    static Layer? Read(string path, out string? problem)
    {
        problem = null;
        if (!File.Exists(path)) return null;
        try
        {
            using var file = File.OpenRead(path);
            return JsonSerializer.Deserialize<Layer>(file, Options) ?? throw new JsonException("The file is empty.");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            problem = e.Message;
            return null;
        }
    }
}
