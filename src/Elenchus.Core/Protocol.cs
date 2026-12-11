using System.Buffers.Binary;
using System.Globalization;

namespace Elenchus;

public record MeterDef(int Id, string Source, string Num, string Name, string Unit, string Low, string High, string Description)
{
    public string Key => $"{Source}/{Num}/{Name}";

    /// Scaling matches FlexLib 4.3.15 (Meter.UpdateValue) for firmware 1.11 and later.
    /// Other units pass through unscaled. The raw value is also kept in captures.
    public double Scale(short raw) => Unit switch
    {
        "dBm" or "dBFS" or "dB" or "SWR" => raw / 128.0,
        "Volts" or "Amps" => raw / 256.0,
        "degC" or "degF" => raw / 64.0,
        _ => raw
    };
}

public static class Protocol
{
    /// Parses "k=v k=v" status text. Tokens without '=' are ignored.
    public static Dictionary<string, string> KeyValues(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = token.IndexOf('=');
            if (eq > 0) result[token[..eq]] = token[(eq + 1)..].TrimEnd('\0');
        }
        return result;
    }

    /// Meter definitions look like "7.src=TX-#7.num=1#7.nam=SWR#7.unit=SWR#..."
    public static IEnumerable<MeterDef> MeterDefs(string body)
    {
        var meters = new Dictionary<int, Dictionary<string, string>>();
        if (body.StartsWith("meter ")) body = body[6..];
        foreach (var part in body.Split('#', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('='), dot = part.IndexOf('.');
            if (dot <= 0 || eq <= dot || !int.TryParse(part[..dot], out int id)) continue;
            if (!meters.TryGetValue(id, out var m)) meters[id] = m = new();
            m[part[(dot + 1)..eq]] = part[(eq + 1)..];
        }
        foreach (var (id, m) in meters)
        {
            string G(string k) => m.GetValueOrDefault(k, "");
            if (G("nam") != "")
                yield return new MeterDef(id, G("src"), G("num"), G("nam"), G("unit"), G("low"), G("hi"), G("desc"));
        }
    }

    /// Severity is carried in bits 24-25 of an M-line message number.
    public static string Severity(uint code) => ((code >> 24) & 0x3) switch
    {
        0 => "info", 1 => "warning", 2 => "error", _ => "fatal"
    };

    public static bool TryHex(string s, out uint value)
    {
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    /// Minimal VITA-49 header walk. Returns false for anything malformed.
    public static bool TryVita(ReadOnlySpan<byte> packet, out uint oui, out ushort packetClass, out ReadOnlySpan<byte> payload)
    {
        oui = 0; packetClass = 0; payload = default;
        if (packet.Length < 4) return false;
        uint header = BinaryPrimitives.ReadUInt32BigEndian(packet);
        int type = (int)(header >> 28);
        bool hasClass = (header & 0x08000000) != 0;
        bool hasTrailer = (header & 0x04000000) != 0;
        int length = (int)(header & 0xFFFF) * 4;
        if (length < 4 || length > packet.Length || !hasClass) return false;

        int offset = 4;
        if (type is 1 or 3 or 4 or 5) offset += 4;          // stream id
        if (offset + 8 > length) return false;
        oui = BinaryPrimitives.ReadUInt32BigEndian(packet[offset..]) & 0x00FFFFFF;
        packetClass = BinaryPrimitives.ReadUInt16BigEndian(packet[(offset + 6)..]);
        offset += 8;
        if (((header >> 22) & 0x3) != 0) offset += 4;       // integer timestamp
        if (((header >> 20) & 0x3) != 0) offset += 8;       // fractional timestamp
        int end = length - (hasTrailer ? 4 : 0);
        if (offset > end) return false;
        payload = packet[offset..end];
        return true;
    }

    public const uint FlexOui = 0x001C2D;
    public const ushort MeterClass = 0x8002;
    public const ushort DiscoveryClass = 0xFFFF;
}
