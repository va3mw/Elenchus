using System.Diagnostics;
using System.Globalization;

namespace Elenchus.App;

sealed partial class MainForm : Form
{
    readonly Tile _txTile = new("TX state", 9);
    readonly Tile _swrTile = new("SWR");
    readonly Tile _powerTile = new("Forward power");
    readonly Tile _tempTile = new("PA temp");
    readonly Tile _fpgaTile = new("FPGA temp");
    readonly Tile _voltATile = new("Volts at PA");
    readonly Tile _voltBTile = new("Volts at CPU");
    readonly Tile _fanTile = new("Main fan");
    readonly Tile _micTile = new("Mic peak");
    readonly double _swrAlarm = KnownCodes.Load().SwrAlarm;
    readonly Settings _settings = Settings.Load();
    readonly ComboBox _address = new() { Width = 320, DropDownStyle = ComboBoxStyle.DropDown };
    readonly Button _connect = new() { Text = "Connect", AutoSize = true };
    readonly Button _find = new() { Text = "Find radios", AutoSize = true };
    readonly Button _mark = new() { Text = "Mark", AutoSize = true, Enabled = false };
    readonly Button _graphs = new() { Text = "Graphs", AutoSize = true };
    readonly ToolStripButton _logs = new("Open log folder");
    readonly ToolStripButton _update = new("Check for update");
    readonly ToolStripButton _firewall = new("Fix firewall");
    readonly ToolStripDropDownButton _help = new("Help");
    readonly ToolStripButton _report = new("Report new codes");
    readonly ToolStripButton _powerTest = new("Power test...");
    readonly ToolStripButton _pastTests = new("Past tests...");
    readonly Findings _findings = new();
    IReadOnlyList<Addition> _additions = KnownCodes.Load().Additions;
    HelpForm? _helpForm;
    GraphForm? _graphForm;
    RadioMonitor? _graphSource;   // kept after disconnect so the graphs can still be read
    readonly CheckBox _keyOnly = new() { Text = "Key meters only", Checked = true, AutoSize = true };
    readonly CheckBox _autoScroll = new() { Text = "Auto-scroll events", Checked = true, AutoSize = true };
    readonly TextBox _note = new() { Dock = DockStyle.Fill, Enabled = false, MaxLength = 1000, PlaceholderText = "Highlight Log Entry and type a note you wish to associate" };
    readonly Label _noteLabel = new() { Text = "Note:", AutoSize = true, Anchor = AnchorStyles.Left };
    readonly Button _addNote = new() { Text = "Add note", AutoSize = true, Enabled = false };
    string? _logDirectory;
    readonly SteadyListView _meters = new();
    readonly SteadyListView _events = new();
    readonly TextBox _status = new()
    {
        ReadOnly = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill,
        Margin = new Padding(6), BackColor = Palette.Page, TabStop = false
    };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer _flash = new() { Interval = 500 };

    readonly string _logRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Elenchus", "logs");

    Session? _session;
    /// Second row of tiles for a PGXL or TGXL, shown only while the radio reports one.
    readonly FlowLayoutPanel _external = new() { Dock = DockStyle.Fill, AutoSize = true, Visible = false, WrapContents = true, Margin = new Padding(0) };
    readonly Dictionary<string, Tile> _externalTiles = new();
    string _externalShape = "";
    /// Row of internet and SmartLink flags, led by a verdict on whether they make sense together.
    readonly Tile _internetTile = new("Internet flags", 10);
    readonly Dictionary<string, Tile> _flagTiles = new[]
        { "wan_connected", "enabled", "server_connected", "radio_authenticated", "server_failure", "server_retry_s" }
        .ToDictionary(name => name, name => new Tile(name, 10));
    readonly Label _internetText = new() { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(6, 1, 3, 3), Text = " " };
    string _host = "";
    long _lastEvent;
    DateTime _connectedAt;
    bool _closing;

    public MainForm(string? host)
    {
        Text = $"Elenchus {AppInfo.Version}: FlexRadio diagnostics";
        ClientSize = new Size(1040, 780);
        MinimumSize = new Size(900, 620);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { /* keep the default icon */ }

        var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(4) };
        var label = new Label { Text = "Radio IP address:", AutoSize = true, Margin = new Padding(3, 8, 3, 0) };
        bar.Controls.AddRange([label, _address, _connect, _find, _mark, _graphs, _keyOnly, _autoScroll]);

        foreach (var (name, width) in new[] { ("Meter", 170), ("Value", 100), ("Unit", 80), ("Min", 90), ("Max", 90), ("Source", 120) })
            _meters.Columns.Add(name, width);
        _events.Columns.Add("#", 50);
        _events.Columns.Add("Time", 90);
        _events.Columns.Add("Severity", 90);
        _events.Columns.Add("Event", 690);

        BackColor = Palette.Page;
        var header = new Label
        {
            Text = "ELENCHUS   FlexRadio diagnostics",
            Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0),
            Padding = new Padding(12, 8, 12, 8),
            BackColor = Palette.Navy, ForeColor = Color.White,
            Font = new Font("Segoe UI", 15, FontStyle.Bold)
        };
        Style(_connect, Palette.Green);
        Style(_find, Palette.Blue);
        Style(_mark, Palette.Purple);
        Style(_graphs, Palette.Blue);

        var tiles = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 9, RowCount = 1 };
        Tile[] all = [_txTile, _swrTile, _powerTile, _tempTile, _fpgaTile, _voltATile, _voltBTile, _fanTile, _micTile];
        for (int i = 0; i < all.Length; i++)
        {
            tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i == 0 ? 14 : 10.75f));
            tiles.Controls.Add(all[i], i, 0);
        }

        Style(_addNote, Palette.Purple);
        var noteBar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1 };
        noteBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        noteBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        noteBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        noteBar.Controls.Add(_noteLabel, 0, 0);
        noteBar.Controls.Add(_note, 1, 0);
        noteBar.Controls.Add(_addNote, 2, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(bar, 0, 1);
        var tileArea = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 4 };
        tileArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tileArea.Controls.Add(tiles, 0, 0);
        tileArea.Controls.Add(_external, 0, 1);
        var internet = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 7, RowCount = 1, Margin = new Padding(3, 0, 3, 0) };
        Tile[] flagRow = [_internetTile, .. _flagTiles.Values];
        for (int i = 0; i < flagRow.Length; i++)
        {
            internet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i == 4 ? 19 : 13.5f));
            internet.Controls.Add(flagRow[i], i, 0);
        }
        tileArea.Controls.Add(internet, 0, 2);
        tileArea.Controls.Add(_internetText, 0, 3);
        layout.Controls.Add(tileArea, 0, 2);
        layout.Controls.Add(_meters, 0, 3);
        layout.Controls.Add(_events, 0, 4);
        layout.Controls.Add(noteBar, 0, 5);
        layout.Controls.Add(_status, 0, 6);
        Controls.Add(layout);

        Temperature.Fahrenheit = _settings.Fahrenheit;
        AlarmLimits.PowerDropPercent = _settings.PowerDropPercent;
        AlarmLimits.ReflectedRisePercent = _settings.ReflectedRisePercent;
        Controls.Add(BuildTopBar());   // added after the layout so that it takes the top edge first
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.F1) { ShowHelp(); e.Handled = true; } };

        AcceptButton = _connect;
        _address.Text = host ?? _settings.LastHost;
        _status.Text = "Enter the radio's IP address and press Enter.";

        _connect.Click += async (_, _) => { if (_session == null) await ConnectAsync(); else await DisconnectAsync(); };
        _find.Click += async (_, _) => await FindAsync();
        _mark.Click += (_, _) => _session?.Monitor.Mark();
        _addNote.Click += (_, _) => AddNote();
        _events.Copied += (copied, total) => _status.Text = $"Copied {copied} of {total} log entries.";
        _events.SelectedIndexChanged += (_, _) =>
        {
            var numbers = SelectedNumbers();
            _noteLabel.Text = numbers.Count == 0 ? "Note:"
                : numbers.Count <= 3 ? $"Note on {string.Join(", ", numbers.Select(n => "#" + n))}:"
                : $"Note on {numbers.Count} entries:";
        };
        // Enter normally means Connect/Disconnect; in the note box it must add the note instead.
        _note.Enter += (_, _) => AcceptButton = _addNote;
        _note.Leave += (_, _) => AcceptButton = _connect;
        _graphs.Click += (_, _) => ShowGraphs();
        _keyOnly.CheckedChanged += (_, _) => _meters.Items.Clear();
        _autoScroll.CheckedChanged += (_, _) => ScrollToNewest();
        _timer.Tick += (_, _) => RefreshView();
        _flash.Tick += (_, _) => _address.BackColor =
            _address.BackColor == Color.Gold ? SystemColors.Window : Color.Gold;
        Shown += async (_, _) => { _address.Focus(); await RemindAboutLogsAsync(); await FindAsync(); };
        FormClosing += OnClosing;
    }

    static void Style(Button button, Color fill)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = fill;
        button.ForeColor = Color.White;
        button.Padding = new Padding(6, 1, 6, 1);
    }

    void ShowTiles(List<MeterRow> meters, string tx)
    {
        double? Read(string name) => meters.FirstOrDefault(m => m.Name == name)?.Value;
        static string Show(double? v, string format, string unit) =>
            v is double x ? x.ToString(format, CultureInfo.InvariantCulture) + unit : "n/a";
        static Color Live(double? v, Color fill) => v == null ? Palette.Grey : fill;

        _txTile.Set(tx == "" ? "n/a" : tx.Replace('_', ' '), tx switch
        {
            "READY" or "RECEIVE" => Palette.Green,
            "TRANSMITTING" or "PTT_REQUESTED" or "UNKEY_REQUESTED" => Palette.Amber,
            "TX_FAULT" or "NOT_READY" or "STUCK_INPUT" or "TIMEOUT" => Palette.Red,
            _ => Palette.Grey
        });

        double? swr = Read("SWR");
        _swrTile.Set(Show(swr, "0.00", ""),
            swr == null ? Palette.Grey : swr >= _swrAlarm ? Palette.Red : swr >= 1.5 ? Palette.Amber : Palette.Green);

        double? dbm = Read("FWDPWR");
        double? watts = dbm == null ? null : dbm <= 0 ? 0 : Math.Pow(10, (dbm.Value - 30) / 10);
        _powerTile.Set(Show(watts, "0", " W"), Live(watts, Palette.Purple));

        double? temp = Read("PATEMP");
        _tempTile.Set(Show(temp, "0", " \u00B0" + Temperature.Letter), Live(temp, Palette.Teal));

        double? fpga = Read("FPGATEMP");
        _fpgaTile.Set(Show(fpga, "0", " \u00B0" + Temperature.Letter), Live(fpga, Palette.Teal));

        double? voltsA = Read("+13.8A"), voltsB = Read("+13.8B"), fan = Read("MAINFAN");
        if (_session?.Monitor.IsAurora == true) _voltATile.Set("n/a", Palette.Grey);   // not a valid reading on Aurora
        else _voltATile.Set(Show(voltsA, "0.00", " V"), Live(voltsA, Palette.Blue));
        _voltBTile.Set(Show(voltsB, "0.00", " V"), Live(voltsB, Palette.Blue));
        _fanTile.Set(Show(fan, "0", " RPM"), Live(fan, Palette.Teal));

        // The mic peak flashes red for two seconds after it goes over 0 dBFS (clipping).
        double? micPeak = Read("MICPEAK");
        bool clipping = _session?.Monitor.MicClipping == true;
        bool flashOn = Environment.TickCount64 / 250 % 2 == 0;
        _micTile.Set(Show(micPeak, "0.0", " dB"),
            clipping ? (flashOn ? Palette.Red : Color.FromArgb(100, 0, 0)) : Live(micPeak, Palette.Blue));
        ShowExternal(_session?.Monitor.External() ?? []);
    }

    /// The internet and SmartLink flags: green is as expected, red is not, grey is not known.
    void ShowInternet(InternetReport? report)
    {
        _internetTile.Set(report?.Verdict ?? "n/a", report?.Verdict switch
        {
            "OK" => Palette.Green,
            "PARTIAL" => Palette.Amber,
            "MISMATCH" or "OFFLINE" or "CHECK" => Palette.Red,
            _ => Palette.Grey
        });
        string text = report?.Explanation ?? " ";
        if (_internetText.Text != text) _internetText.Text = text;
        foreach (var (name, tile) in _flagTiles)
        {
            var flag = report?.Flags.FirstOrDefault(f => f.Name == name);
            tile.Set(flag?.Value ?? "n/a", flag?.Good switch { true => Palette.Green, false => Palette.Red, _ => Palette.Grey });
        }
    }

    /// Tiles for the Power Genius XL (power, SWR, drive, drain current, temperature) and the
    /// Tuner Genius XL (power, SWR), from the meters the radio relays.
    void ShowExternal(List<RadioMonitor.ExternalReading> devices)
    {
        string shape = string.Join(",", devices.Select(d => d.Kind));
        if (shape != _externalShape)
        {
            _externalShape = shape;
            _external.Controls.Clear();
            _externalTiles.Clear();
            foreach (var device in devices)
                foreach (string what in device.Kind == "TGXL" ? new[] { "power", "SWR" } : new[] { "power", "SWR", "drive", "Id", "temp" })
                {
                    var tile = new Tile($"{device.Kind} {what}") { Dock = DockStyle.None, Width = 120 };
                    _externalTiles[$"{device.Kind}/{what}"] = tile;
                    _external.Controls.Add(tile);
                }
            _external.Visible = devices.Count > 0;
        }

        static string Show(double? v, string format, string unit) =>
            v is double x ? x.ToString(format, CultureInfo.InvariantCulture) + unit : "n/a";
        static Color Live(double? v, Color fill) => v == null ? Palette.Grey : fill;
        foreach (var device in devices)
        {
            void Put(string what, double? value, string format, string unit, Color fill)
            {
                if (_externalTiles.TryGetValue($"{device.Kind}/{what}", out var tile)) tile.Set(Show(value, format, unit), Live(value, fill));
            }
            Put("power", device.Watts, "0", " W", Palette.Purple);
            Put("SWR", device.Swr, "0.00", "",
                device.Swr is not { } swr ? Palette.Grey : swr >= _swrAlarm ? Palette.Red : swr >= 1.5 ? Palette.Amber : Palette.Green);
            Put("drive", device.DriveWatts, "0.0", " W", Palette.Purple);
            Put("Id", device.Amps, "0.0", " A", Palette.Blue);
            Put("temp", device.Celsius is { } c ? Temperature.Chosen(c) : null, "0", " \u00B0" + Temperature.Letter, Palette.Teal);
        }
    }

    static Color Tint(string unit) => unit switch
    {
        "Volts" or "Amps" => Color.FromArgb(222, 235, 252),
        "degC" or "degF" => Color.FromArgb(255, 234, 214),
        "RPM" => Color.FromArgb(218, 243, 226),
        "SWR" or "dBm" or "bits" => Color.FromArgb(238, 230, 250),
        _ => SystemColors.Window
    };

    async Task FindAsync()
    {
        bool expand = false;
        _find.Enabled = false;
        _find.Text = "Searching...";
        if (_session == null) _status.Text = "Searching for radios...";
        _address.BackColor = Color.Gold;
        _flash.Start();
        try
        {
            // Listen for broadcasts and scan at the same time; either can find a radio.
            var prefixes = new[] { Discovery.PrefixOf(_address.Text), Discovery.PrefixOf(_settings.LastHost) }
                .OfType<string>().Concat(Discovery.LocalPrefixes()).ToList();
            var heard = ListenSafelyAsync();
            var scanned = Task.Run(() => Discovery.ScanAsync(prefixes));
            await Task.WhenAll(heard, scanned);
            if (IsDisposed) return;

            var radios = heard.Result.Concat(scanned.Result)
                .GroupBy(r => r.Ip).Select(g => g.First())
                .OrderBy(r => Version.TryParse(r.Ip, out var v) ? v : new Version()).ToList();
            string typed = _address.Text;
            _address.Items.Clear();
            foreach (var radio in radios) _address.Items.Add(radio);
            _address.Text = typed == "" && radios.Count > 0 ? radios[0].ToString() : typed;
            if (_session != null) return;
            _status.Text = radios.Count == 0
                ? "No radio found. Type its IP address, or a range such as 192.168.1.x and press Find radios."
                : $"Found {radios.Count} radio(s). Pick one from the list or type an address, then press Enter.";
            _status.Text += $"  (Broadcast: {Discovery.PacketsHeard} packets, {heard.Result.Count} radios. Scan: {scanned.Result.Count}.)";
            expand = radios.Count > 0;
        }
        catch (Exception e)
        {
            if (!IsDisposed && _session == null) _status.Text = $"Search failed ({e.Message}). Type the IP address.";
        }
        finally
        {
            if (!IsDisposed)
            {
                _flash.Stop();
                _address.BackColor = SystemColors.Window;
                _find.Enabled = true;
                _find.Text = "Find radios";
                if (expand)
                {
                    // Open after the button is restored, so a focus change cannot close the list.
                    _address.Focus();
                    _address.DroppedDown = true;
                    Cursor.Current = Cursors.Default;
                }
            }
        }
    }

    static async Task<List<FoundRadio>> ListenSafelyAsync()
    {
        try { return await Discovery.ListenAsync(TimeSpan.FromSeconds(5)); }
        catch (System.Net.Sockets.SocketException) { return []; }  // the scan still runs
    }

    async Task ConnectAsync()
    {
        string host = _address.Text.Trim().Split(' ')[0];
        if (host == "") { _address.Focus(); return; }
        _connect.Enabled = false;
        _status.Text = $"Connecting to {host}...";
        try
        {
            _session = await Session.ConnectAsync(host, 4992, _logRoot, _findings);
            _host = host;
            _settings.LastHost = host;
            _settings.Save();
            _lastEvent = 0;
            _connectedAt = DateTime.Now;
            _graphSource = _session.Monitor;
            _meters.Items.Clear();
            _events.Items.Clear();
            _connect.Text = "Disconnect";
            _connect.BackColor = Palette.Red;
            _mark.Enabled = true;
            _note.Enabled = _addNote.Enabled = true;
            _logDirectory = _session.LogDirectory;
            _address.Enabled = false;
            _timer.Start();
        }
        catch (Exception e)
        {
            _status.Text = $"Could not connect to {host}: {e.Message}";
        }
        finally { _connect.Enabled = true; }
    }

    async Task DisconnectAsync()
    {
        var session = _session;
        if (session == null) return;
        _session = null;
        _timer.Stop();
        _connect.Enabled = false;
        await session.DisposeAsync();
        ShowEvents(session.Monitor);   // anything logged while closing
        _connect.Text = "Connect";
        _connect.BackColor = Palette.Green;
        ShowTiles([], "");
        ShowInternet(null);
        _connect.Enabled = true;
        _mark.Enabled = false;
        _address.Enabled = true;
        _status.Text = $"Disconnected. Logs are in {session.LogDirectory}";
    }

    async void RefreshView()
    {
        var session = _session;
        if (session == null) return;

        var readings = Readings(session.Monitor);
        ShowMeters(readings);
        ShowTiles(readings, session.Monitor.TxState);
        ShowInternet(session.Monitor.Internet());

        ShowEvents(session.Monitor);
        CountFindings();
        if (_graphForm is { IsDisposed: false, Visible: true }) _graphForm.ShowHistory(session.Monitor.History(), session.Monitor.Faults());

        string tx = session.Monitor.TxState;
        long packets = session.Monitor.MeterPackets;
        // Leave the line alone while the user has text selected in it.
        if (_status.SelectionLength == 0) _status.Text = packets == 0 && DateTime.Now - _connectedAt > TimeSpan.FromSeconds(5)
            ? $"Connected to {_host}, but no meter data. Press Fix firewall, then reconnect."
            : $"Connected to {_host}   TX state: {(tx == "" ? "no report yet" : tx)}   Meter packets: {packets}";

        if (session.Ended) await DisconnectAsync();
    }

    static List<MeterRow> Readings(RadioMonitor monitor) => monitor.Meters().Select(Temperature.Show).ToList();

    void ShowEvents(RadioMonitor monitor)
    {
        bool added = false;
        foreach (var e in monitor.EventsAfter(_lastEvent))
        {
            AddEventRow(e);
            added |= e.About is not { Count: > 0 };
        }
        while (_events.Items.Count > 500) _events.Items.RemoveAt(0);
        // Do not jump away from a note that was just placed higher up the list.
        if (added) ScrollToNewest();
    }

    void AddEventRow(EventEntry e)
    {
        var item = new ListViewItem(new[] { e.Sequence.ToString(), e.Time.ToString("HH:mm:ss"), e.Severity, e.Text })
            { ToolTipText = e.Text, Tag = e.Time };
        if (e.Severity == "alarm") item.ForeColor = Color.White;
        item.BackColor = e.Severity switch
        {
            "alarm" => Palette.Red,
            "fatal" or "error" => Color.MistyRose,
            "warning" => Color.LightYellow,
            "new" => Color.LightCyan,
            "note" => Color.Honeydew,
            _ => SystemColors.Window
        };
        // Oldest at the top, newest at the bottom, except that a note sits under the entry it is about.
        int place = PlaceFor(e.About);
        if (place >= 0)
        {
            item.Name = e.About!.Max().ToString();
            item.SubItems[3].Text = "\u21B3 " + e.Text;
            _events.Items.Insert(place, item);
            if (_autoScroll.Checked) item.EnsureVisible();
        }
        else _events.Items.Add(item);
        _lastEvent = e.Sequence;

        // Flag the entries a note refers to.
        foreach (long number in e.About ?? [])
            foreach (ListViewItem target in _events.Items)
                if (target != item && target.Text == number.ToString())
                    target.SubItems[3].Text += $"   [see note #{e.Sequence}]";
    }

    /// Where an attached note goes: after the last entry it refers to and any notes already
    /// under it. Returns -1 for everything else, which goes at the end of the list.
    int PlaceFor(IReadOnlyList<long>? about)
    {
        if (about is not { Count: > 0 }) return -1;
        string target = about.Max().ToString();
        var block = new HashSet<string> { target };
        for (int i = 0; i < _events.Items.Count; i++)
        {
            if (_events.Items[i].Text != target) continue;
            int next = i + 1;
            while (next < _events.Items.Count && block.Contains(_events.Items[next].Name))
                block.Add(_events.Items[next++].Text);
            return next;
        }
        return -1;   // the entry is no longer listed
    }

    List<long> SelectedNumbers() =>
        _events.SelectedItems.Cast<ListViewItem>().Select(i => long.Parse(i.Text)).Order().ToList();

    /// Adds a comment to the current log, or to the last one after a disconnect.
    /// If entries are selected, the note is attached to them.
    void AddNote()
    {
        string text = _note.Text.Trim();
        if (text == "" || _logDirectory == null) return;
        var about = SelectedNumbers();
        if (_session != null)
        {
            _session.Monitor.UserNote(text, about);   // appears in the list on the next refresh
        }
        else
        {
            var now = DateTime.Now;
            long number = _lastEvent + 1;
            string full = RadioMonitor.NoteText(text, about);
            try
            {
                string stamp = now.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                File.AppendAllText(Path.Combine(_logDirectory, "events.log"), $"{stamp} #{number} [NOTE] {full}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _status.Text = $"Could not save the note: {e.Message}";
                return;
            }
            AddEventRow(new EventEntry(number, now, "note", full, about));
            if (about.Count == 0) ScrollToNewest();
        }
        _note.Clear();
        _events.SelectedItems.Clear();
    }

    void ScrollToNewest()
    {
        if (_autoScroll.Checked && _events.Items.Count > 0)
            _events.Items[_events.Items.Count - 1].EnsureVisible();
    }

    void ShowMeters(List<MeterRow> all)
    {
        var rows = all.Where(m => !_keyOnly.Checked || m.IsKey)
            .OrderBy(m => m.Unit).ThenBy(m => m.Name).ThenBy(m => m.Id).ToList();

        bool same = rows.Count == _meters.Items.Count
            && rows.Select((m, i) => (int)_meters.Items[i].Tag! == m.Id).All(x => x);

        _meters.BeginUpdate();
        if (!same)
        {
            _meters.Items.Clear();
            foreach (var m in rows)
                _meters.Items.Add(new ListViewItem(new[] { m.Name, "", m.Unit, "", "", $"{m.Source} {m.Num}" })
                    { Tag = m.Id, ToolTipText = m.Description, BackColor = Tint(m.Unit) });
        }
        for (int i = 0; i < rows.Count; i++)
        {
            Set(_meters.Items[i], 1, Format(rows[i].Value));
            Set(_meters.Items[i], 3, Format(rows[i].Min));
            Set(_meters.Items[i], 4, Format(rows[i].Max));
        }
        _meters.EndUpdate();

        static void Set(ListViewItem item, int column, string text)
        {
            if (item.SubItems[column].Text != text) item.SubItems[column].Text = text;
        }
        static string Format(double? v) => v?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
    }

    void OpenLogs()
    {
        Directory.CreateDirectory(_logRoot);
        Process.Start(new ProcessStartInfo(_session?.LogDirectory ?? _logRoot) { UseShellExecute = true });
    }

    async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_session == null || _closing) return;
        e.Cancel = true;
        _closing = true;
        await DisconnectAsync();
        Close();
    }
}
