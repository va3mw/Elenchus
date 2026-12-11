using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Elenchus;

public record FoundRadio(string Ip, string Model, string Nickname)
{
    public override string ToString() => $"{Ip}   {Model} {Nickname}".TrimEnd();
}

public static class Discovery
{
    /// Datagrams received on UDP 4992 during the last listen, whether or not they parsed.
    public static int PacketsHeard { get; private set; }

    /// Listens for the radio's discovery broadcast on UDP 4992.
    public static async Task<List<FoundRadio>> ListenAsync(TimeSpan duration)
    {
        PacketsHeard = 0;
        using var socket = new UdpClient();
        socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.Client.Bind(new IPEndPoint(IPAddress.Any, 4992));
        var radios = new Dictionary<string, FoundRadio>();
        using var timeout = new CancellationTokenSource(duration);
        try
        {
            while (true)
            {
                var d = await socket.ReceiveAsync(timeout.Token);
                PacketsHeard++;
                if (!Protocol.TryVita(d.Buffer, out var oui, out var cls, out var payload)
                    || oui != Protocol.FlexOui || cls != Protocol.DiscoveryClass) continue;
                var kv = Protocol.KeyValues(Encoding.UTF8.GetString(payload));
                if (kv.TryGetValue("ip", out var ip))
                    radios[ip] = new FoundRadio(ip, kv.GetValueOrDefault("model", ""), kv.GetValueOrDefault("nickname", ""));
            }
        }
        catch (OperationCanceledException) { }
        return radios.Values.ToList();
    }

    /// "192.168.1.50" or "192.168.1.x" gives "192.168.1". Private ranges only.
    public static string? PrefixOf(string address)
    {
        var p = address.Trim().Split(' ')[0].Split('.');
        if (p.Length != 4 || !byte.TryParse(p[0], out var a) || !byte.TryParse(p[1], out var b) || !byte.TryParse(p[2], out var c))
            return null;
        bool isPrivate = a == 10 || a == 127 || (a == 172 && b is >= 16 and <= 31) || (a == 192 && b == 168);
        return isPrivate ? $"{a}.{b}.{c}" : null;
    }

    /// The /24 around each private IPv4 address this computer holds.
    public static IEnumerable<string> LocalPrefixes() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(u => PrefixOf(u.Address.ToString()))
            .OfType<string>();

    /// Tries the API port on every address in each /24. Finds radios that broadcasts miss.
    public static async Task<List<FoundRadio>> ScanAsync(IEnumerable<string> prefixes, int port = 4992)
    {
        using var limit = new SemaphoreSlim(64);
        var probes = prefixes.Distinct().Take(6)
            .SelectMany(prefix => Enumerable.Range(1, 254).Select(host => $"{prefix}.{host}"))
            .Select(async ip =>
            {
                await limit.WaitAsync();
                try { return await ProbeAsync(ip, port); }
                finally { limit.Release(); }
            }).ToList();
        return (await Task.WhenAll(probes)).OfType<FoundRadio>().ToList();
    }

    /// Returns null unless the address answers like a SmartSDR radio. Sends only "info".
    static async Task<FoundRadio?> ProbeAsync(string ip, int port)
    {
        try
        {
            using var tcp = new TcpClient();
            using (var connect = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
                await tcp.ConnectAsync(ip, port, connect.Token);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var stream = tcp.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var first = await reader.ReadLineAsync(timeout.Token);
            if (first == null || !first.StartsWith('V')) return null;

            var radio = new FoundRadio(ip, "", "");
            try
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes("C1|info\n"), timeout.Token);
                while (await reader.ReadLineAsync(timeout.Token) is { } line)
                {
                    if (!line.StartsWith("R1|")) continue;
                    radio = new FoundRadio(ip, Field(line, "model"), Field(line, "name"));
                    break;
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException) { }
            return radio;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException) { return null; }
    }

    static string Field(string line, string name) => Regex.Match(line, $"[|,]{name}=\"([^\"]*)\"").Groups[1].Value;
}
