using System.Text;
using System.Text.RegularExpressions;

namespace Elenchus;

/// Something the radio sent that Elenchus does not know.
public record Finding(string Kind, string Value, string Context);

/// Collects unknown codes across every connection made while the program runs.
public class Findings
{
    readonly object _gate = new();
    readonly Dictionary<(string, string), Finding> _items = new();
    readonly SortedSet<string> _radios = new();
    string _model = "", _firmware = "";

    public void Add(string kind, string value, string context)
    {
        lock (_gate)
            if (_items.Count < 100)
                _items.TryAdd((kind, value), new Finding(kind, Report.Scrub(value), Report.Scrub(context)));
    }

    /// Picks the model and firmware out of a command reply. Nothing else in it is kept.
    public void Radio(string reply)
    {
        var model = Regex.Match(reply, "(?:^|,)model=\"?([A-Za-z0-9-]+)");
        var firmware = Regex.Match(reply, @"(?:^|#)SmartSDR-MB=([0-9.]+)");
        if (!model.Success && !firmware.Success) return;
        lock (_gate)
        {
            if (model.Success) (_model, _firmware) = (model.Groups[1].Value, "");
            if (!firmware.Success) return;
            _firmware = firmware.Groups[1].Value;
            _radios.Add($"{(_model == "" ? "model unknown" : _model)}, firmware {_firmware}");
        }
    }

    public List<Finding> Items() { lock (_gate) return _items.Values.ToList(); }

    public List<string> Radios()
    {
        lock (_gate)
            return _radios.Count > 0 ? _radios.ToList() : _model == "" ? new() : new() { _model };
    }
}

/// Builds the GitHub issue that sends new codes back to the author.
public static class Report
{
    /// GitHub refuses very long addresses.
    public const int LongestAddress = 7000;

    /// Removes things that identify a station: addresses, serial numbers, call sign and names.
    public static string Scrub(string text)
    {
        text = Regex.Replace(text,
            @"\b(callsign|nickname|name|station|program|gps|ip|netmask|gateway|mac|serial|chassis_serial|client_id|client_handle|tx_client_handle)=(""[^""]*""|[^\s,#|]*)",
            "$1=(removed)", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\b(\d{1,3}\.){3}\d{1,3}\b", "(address removed)");
        text = Regex.Replace(text, @"\b([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", "(address removed)");
        return Regex.Replace(text, @"\b\d{4}-\d{4}-\d{4}-\d{4}\b", "(serial removed)");
    }

    public static string Title(IReadOnlyList<Finding> found, IReadOnlyList<Addition> added)
    {
        string list = string.Join(", ", found.Select(f => f.Value).Concat(added.Select(a => Scrub(a.Key))).Distinct());
        return "New codes: " + (list.Length > 70 ? list[..70] + "..." : list);
    }

    public static string Body(string version, IReadOnlyList<string> radios,
        IReadOnlyList<Finding> found, IReadOnlyList<Addition> added)
    {
        var text = new StringBuilder();
        text.AppendLine("What was happening (optional):").AppendLine().AppendLine();
        text.AppendLine($"Elenchus {version}");
        text.AppendLine($"Radio: {(radios.Count == 0 ? "not known" : string.Join("; ", radios))}");
        if (found.Count > 0)
        {
            text.AppendLine().AppendLine("Sent by the radio and not in the dictionary:").AppendLine("```");
            foreach (var f in found) text.AppendLine($"{f.Kind} {f.Value}: {f.Context}");
            text.AppendLine("```");
        }
        if (added.Count > 0)
        {
            text.AppendLine().AppendLine("Added to the dictionary by this user:").AppendLine("```");
            foreach (var a in added) text.AppendLine($"{a.Section} \"{Scrub(a.Key)}\": \"{Scrub(a.Value)}\"");
            text.AppendLine("```");
        }
        return text.ToString();
    }

    public static string Address(string title, string body) =>
        $"{Updater.ProjectPage.TrimEnd('/')}/issues/new?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";
}
