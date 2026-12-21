using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Elenchus;

public static class AppInfo
{
    public static string Version => typeof(AppInfo).Assembly.GetName().Version!.ToString(3);
}

/// One connection to a radio. On its own it sends only identification, subscription and ping
/// commands. The power test, run by the operator, is the only thing that sends anything else.
public sealed class Session : IAsyncDisposable, IRadioControl
{
    readonly TcpClient _tcp;
    readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Any, 0));
    readonly Recorder _recorder;
    readonly CancellationTokenSource _stop = new();
    Task _tasks = Task.CompletedTask;
    int _sequence;

    public RadioMonitor Monitor { get; }
    public string LogDirectory { get; }
    /// True once the connection has ended, for any reason.
    public bool Ended => _stop.IsCancellationRequested;

    Session(TcpClient tcp, string logDirectory, Findings? findings)
    {
        _tcp = tcp;
        LogDirectory = logDirectory;
        _recorder = new Recorder(logDirectory);
        var codes = KnownCodes.Load();
        Monitor = new RadioMonitor(codes, _recorder, findings);
        Monitor.Note($"Elenchus {AppInfo.Version}");
        if (codes.Problem != null)
            Monitor.Note($"Not all of the dictionary could be read: {codes.Problem}");
    }

    public static async Task<Session> ConnectAsync(string host, int port, string logRoot, Findings? findings = null)
    {
        var tcp = new TcpClient();
        try { await tcp.ConnectAsync(host, port).WaitAsync(TimeSpan.FromSeconds(8)); }
        catch { tcp.Dispose(); throw; }
        var session = new Session(tcp, Path.Combine(logRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss")), findings);
        session._tasks = Task.WhenAll(Task.Run(session.ReadTcp), Task.Run(session.ReadUdp), Task.Run(session.Run),
            Task.Run(session.ReadDiscovery));
        return session;
    }

    readonly SemaphoreSlim _writing = new(1, 1);

    async Task Send(string command)
    {
        // The ping loop and the power test both write, so take turns.
        await _writing.WaitAsync(_stop.Token);
        try
        {
            string line = $"C{++_sequence}|{command}";
            Monitor.Sent(line);
            await _tcp.GetStream().WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), _stop.Token);
        }
        finally { _writing.Release(); }
    }

    public Task SendAsync(string command) => Send(command);
    public List<GuiClient> GuiClients() => Monitor.GuiClients();
    public RadioState State(string clientHandle) => Monitor.State(clientHandle);
    public IReadOnlyList<string> ProblemsSince(DateTime time) => Monitor.ProblemsSince(time);

    /// Runs a loop and ends the whole session if it fails or returns.
    async Task Guard(string name, Func<Task> body)
    {
        try { await body(); }
        catch (OperationCanceledException) { }
        catch (Exception e) { Monitor.Note($"{name} stopped: {e.Message}"); }
        finally { _stop.Cancel(); }
    }

    Task ReadTcp() => Guard("Radio connection", async () =>
    {
        using var reader = new StreamReader(_tcp.GetStream(), Encoding.UTF8, false, 4096, leaveOpen: true);
        while (await reader.ReadLineAsync(_stop.Token) is { } line) Monitor.Line(line);
        Monitor.Note("Radio closed the connection");
    });

    Task ReadUdp() => Guard("Meter stream", async () =>
    {
        var radio = ((IPEndPoint)_tcp.Client.RemoteEndPoint!).Address.MapToIPv4();
        while (true)
        {
            var datagram = await _udp.ReceiveAsync(_stop.Token);
            if (!datagram.RemoteEndPoint.Address.Equals(radio)) continue;
            if (Protocol.TryVita(datagram.Buffer, out var oui, out var cls, out var payload)
                && oui == Protocol.FlexOui && cls == Protocol.MeterClass)
                Monitor.MeterPacket(payload);
        }
    });

    /// Watches the discovery broadcasts for wan_connected. Optional: if the port cannot be opened
    /// the session carries on without it.
    async Task ReadDiscovery()
    {
        try
        {
            string radio = ((IPEndPoint)_tcp.Client.RemoteEndPoint!).Address.MapToIPv4().ToString();
            using var socket = new UdpClient();
            socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Client.Bind(new IPEndPoint(IPAddress.Any, 4992));
            while (true)
            {
                var d = await socket.ReceiveAsync(_stop.Token);
                if (Protocol.TryVita(d.Buffer, out var oui, out var cls, out var payload)
                    && oui == Protocol.FlexOui && cls == Protocol.DiscoveryClass)
                    Monitor.DiscoveryPacket(d.RemoteEndPoint.Address.MapToIPv4().ToString(), radio,
                        Protocol.KeyValues(Encoding.UTF8.GetString(payload)));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            Monitor.Note($"Not listening for discovery broadcasts, so wan_connected is not shown: {e.Message}");
        }
    }

    Task Run() => Guard("Command channel", async () =>
    {
        await Send("client program Elenchus");
        await Send($"client udpport {((IPEndPoint)_udp.Client.LocalEndPoint!).Port}");
        await Send("info");
        await Send("version");
        foreach (var what in new[] { "meter all", "radio all", "tx all", "atu all", "amplifier all", "slice all", "client all" })
            await Send("sub " + what);
        await Send("meter list");
        for (int second = 1; ; second++)
        {
            await Task.Delay(1000, _stop.Token);
            Monitor.Tick();
            if (second % 5 == 0) await Send("ping");
        }
    });

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _tasks;
        _udp.Dispose();
        _tcp.Dispose();
        _recorder.Dispose();
    }
}
