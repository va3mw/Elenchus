namespace Elenchus;

/// One flag as shown in the main window. Good is null when there is nothing to judge yet.
public record InternetFlag(string Name, string Value, bool? Good, string Healthy);

/// The radio's internet and SmartLink flags, and whether they make sense together.
/// Verdict is WAITING, OK, PARTIAL, CHECK, OFFLINE or MISMATCH.
public record InternetReport(string Verdict, string Explanation, IReadOnlyList<InternetFlag> Flags)
{
    public bool Wrong => Verdict is "CHECK" or "OFFLINE" or "MISMATCH";
}

/// Compares what the radio's discovery broadcast says (wan_connected) with what the radio says
/// on its own connection (the "wan" status). Not thread safe: RadioMonitor locks around it.
public sealed class InternetFlags
{
    /// A radio broadcasts about once a second, so this long without one means it is not heard.
    static readonly TimeSpan Stale = TimeSpan.FromSeconds(15);

    readonly Dictionary<string, string> _wan = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (string Value, bool Direct, DateTime At)> _heard = new();

    /// The radio usually sends only some of the fields, so merge with what it said before.
    public void Status(string status)
    {
        foreach (var (key, value) in Protocol.KeyValues(status)) _wan[key] = value;
    }

    /// A discovery broadcast describing this radio. The sender differs from the radio's own
    /// address when a relay, such as Broadcast Wedge, announces it.
    public void Discovery(string sender, IReadOnlyDictionary<string, string> packet, DateTime now) =>
        _heard[sender] = (packet.GetValueOrDefault("wan_connected", "missing"), packet.GetValueOrDefault("ip") == sender, now);

    public InternetReport Report(DateTime now)
    {
        var heard = _heard.Where(h => now - h.Value.At < Stale).OrderBy(h => h.Key).ToList();
        // If two senders disagree, show the bad one: that is the one worth seeing.
        var shown = heard.OrderBy(h => h.Value.Value == "1" ? 1 : 0).FirstOrDefault();
        string discovery = heard.Count == 0 ? "not heard" : shown.Value.Value;
        string from = heard.Count == 0 ? "" : shown.Value.Direct ? "the radio's own broadcast" : $"a broadcast relayed by {shown.Key}";

        InternetFlag Wan(string name, string healthy)
        {
            if (!_wan.TryGetValue(name, out var value)) return new(name, "n/a", null, healthy);
            if (value == "" && healthy == "none") value = "none";
            return new(name, value, value == healthy, healthy);
        }
        var flags = new List<InternetFlag>
        {
            new("wan_connected", discovery, discovery is "not heard" or "missing" ? null : discovery == "1", "1"),
            Wan("enabled", "1"), Wan("server_connected", "1"), Wan("radio_authenticated", "1"),
            Wan("server_failure", "none"), Wan("server_retry_s", "0")
        };
        InternetReport Say(string verdict, string text) => new(verdict, text, flags);

        bool? broadcast = flags[0].Good, server = flags[2].Good;
        string failure = flags[4].Good == false ? $" The radio gives the reason as {flags[4].Value}." : "";

        if (server == null)
            return broadcast == false
                ? Say("CHECK", $"wan_connected is 0 in {from}, and the radio has not sent its SmartLink status.")
                : Say("WAITING", "Waiting for the radio to send its SmartLink status.");
        if (broadcast == false && server == true)
            return Say("MISMATCH", $"The radio is connected to SmartLink, but {from} says wan_connected=0. That broadcast is wrong or out of date.");
        if (broadcast == true && server == false)
            return Say("MISMATCH", $"{char.ToUpperInvariant(from[0])}{from[1..]} says wan_connected=1, but the radio is not connected to SmartLink.{failure}");
        if (server == false)
            return Say("OFFLINE", $"The radio is not connected to SmartLink.{failure}");

        var bad = flags.Where(f => f.Good == false).Select(f => $"{f.Name} is {f.Value}, expected {f.Healthy}").ToList();
        if (bad.Count > 0) return Say("CHECK", string.Join("; ", bad) + ".");
        if (broadcast == null)
            return Say("PARTIAL", heard.Count == 0
                ? "The SmartLink status is good. This PC does not hear the radio's discovery broadcast, so wan_connected is not known."
                : "The SmartLink status is good. The discovery broadcast does not include wan_connected.");
        return Say("OK", "All flags are good. If a Maestro still says the radio has no internet access, look at the Maestro.");
    }
}
