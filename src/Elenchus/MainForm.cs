using System.Diagnostics;
using System.Globalization;

namespace Elenchus.App;

sealed class SteadyListView : ListView
{
    public SteadyListView()
    {
        DoubleBuffered = true;
        View = View.Details;
        FullRowSelect = true;
        Dock = DockStyle.Fill;
        ShowItemToolTips = true;
        MultiSelect = true;
        HideSelection = false;

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Copy selected", null, (_, _) => Copy(everything: false)) { ShortcutKeyDisplayString = "Ctrl+C" });
        menu.Items.Add(new ToolStripMenuItem("Select all", null, (_, _) => SelectEverything()) { ShortcutKeyDisplayString = "Ctrl+A" });
        menu.Items.Add(new ToolStripMenuItem("Copy all", null, (_, _) => Copy(everything: true)));
        ContextMenuStrip = menu;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.C) { Copy(everything: false); e.SuppressKeyPress = true; }
        else if (e.Control && e.KeyCode == Keys.A) { SelectEverything(); e.SuppressKeyPress = true; }
        base.OnKeyDown(e);
    }

    void SelectEverything()
    {
        foreach (ListViewItem item in Items) item.Selected = true;
    }

    /// Copies rows as tab-separated text. Rows tagged with a time (events) are
    /// written with the full date, ready to paste into a report.
    void Copy(bool everything)
    {
        var rows = Items.Cast<ListViewItem>().Where(i => everything || i.Selected).ToList();
        if (rows.Count == 0) return;

        var lines = rows.Select(item =>
        {
            var cells = item.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(c => c.Text).ToArray();
            if (item.Tag is DateTime time) cells[1] = time.ToString("yyyy-MM-dd HH:mm:ss");
            if (item.Tag is DateTime) cells[0] = "#" + cells[0];
            return string.Join("\t", cells);
        });
        try { Clipboard.SetDataObject(string.Join(Environment.NewLine, lines), true, 5, 100); }
        catch (System.Runtime.InteropServices.ExternalException) { }  // clipboard held by another program
    }
}

static class Palette
{
    public static readonly Color Navy = Color.FromArgb(18, 40, 76);
    public static readonly Color Page = Color.FromArgb(240, 244, 250);
    public static readonly Color Blue = Color.FromArgb(29, 94, 168);
    public static readonly Color Teal = Color.FromArgb(0, 112, 112);
    public static readonly Color Green = Color.FromArgb(30, 120, 60);
    public static readonly Color Amber = Color.FromArgb(160, 88, 0);
    public static readonly Color Red = Color.FromArgb(180, 35, 30);
    public static readonly Color Purple = Color.FromArgb(100, 60, 150);
    public static readonly Color Grey = Color.FromArgb(100, 108, 120);
}

/// A large coloured reading with a caption. White text on a dark fill.
sealed class Tile : TableLayoutPanel
{
    readonly Label _value;

    public Tile(string caption, float valueSize = 13)
    {
        Dock = DockStyle.Fill;
        AutoSize = true;
        ColumnCount = 1;
        RowCount = 2;
        Margin = new Padding(3, 2, 3, 2);
        Padding = new Padding(2);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var title = new Label { Text = caption, Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White };
        _value = new Label { Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White, Font = new Font("Segoe UI", valueSize, FontStyle.Bold) };
        Controls.Add(title, 0, 0);
        Controls.Add(_value, 0, 1);
        Set("n/a", Palette.Grey);
    }

    public void Set(string value, Color fill)
    {
        if (_value.Text != value) _value.Text = value;
        if (BackColor != fill) BackColor = fill;
    }
}

sealed class MainForm : Form
{
    readonly Tile _txTile = new("TX state", 10);
    readonly Tile _swrTile = new("SWR");
    readonly Tile _powerTile = new("Forward power");
    readonly Tile _tempTile = new("PA temp");
    readonly Tile _fpgaTile = new("FPGA temp");
    readonly Tile _voltATile = new("Volts at PA");
    readonly Tile _voltBTile = new("Volts at CPU");
    readonly Tile _fanTile = new("Main fan");
    readonly double _swrAlarm = KnownCodes.Load().SwrAlarm;
    readonly Settings _settings = Settings.Load();
    readonly ComboBox _address = new() { Width = 320, DropDownStyle = ComboBoxStyle.DropDown };
    readonly Button _connect = new() { Text = "Connect", AutoSize = true };
    readonly Button _find = new() { Text = "Find radios", AutoSize = true };
    readonly Button _mark = new() { Text = "Mark", AutoSize = true, Enabled = false };
    readonly Button _logs = new() { Text = "Open log folder", AutoSize = true };
    readonly Button _graphs = new() { Text = "Graphs", AutoSize = true };
    GraphForm? _graphForm;
    RadioMonitor? _graphSource;   // kept after disconnect so the graphs can still be read
    readonly CheckBox _keyOnly = new() { Text = "Key meters only", Checked = true, AutoSize = true };
    readonly CheckBox _autoScroll = new() { Text = "Auto-scroll events", Checked = true, AutoSize = true };
    readonly TextBox _note = new() { Dock = DockStyle.Fill, Enabled = false, MaxLength = 1000, PlaceholderText = "Type a comment for the log and press Enter" };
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

        var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(4) };
        var label = new Label { Text = "Radio IP address:", AutoSize = true, Margin = new Padding(3, 8, 3, 0) };
        bar.Controls.AddRange([label, _address, _connect, _find, _mark, _graphs, _logs, _keyOnly, _autoScroll]);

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
        Style(_logs, Palette.Teal);
        Style(_graphs, Palette.Blue);

        var tiles = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 8, RowCount = 1 };
        Tile[] all = [_txTile, _swrTile, _powerTile, _tempTile, _fpgaTile, _voltATile, _voltBTile, _fanTile];
        for (int i = 0; i < all.Length; i++)
        {
            tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i == 0 ? 16 : 12));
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
        layout.Controls.Add(tiles, 0, 2);
        layout.Controls.Add(_meters, 0, 3);
        layout.Controls.Add(_events, 0, 4);
        layout.Controls.Add(noteBar, 0, 5);
        layout.Controls.Add(_status, 0, 6);
        Controls.Add(layout);

        AcceptButton = _connect;
        _address.Text = host ?? _settings.LastHost;
        _status.Text = "Enter the radio's IP address and press Enter.";

        _connect.Click += async (_, _) => { if (_session == null) await ConnectAsync(); else await DisconnectAsync(); };
        _find.Click += async (_, _) => await FindAsync();
        _mark.Click += (_, _) => _session?.Monitor.Mark();
        _addNote.Click += (_, _) => AddNote();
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
        _logs.Click += (_, _) => OpenLogs();
        _graphs.Click += (_, _) => ShowGraphs();
        _keyOnly.CheckedChanged += (_, _) => _meters.Items.Clear();
        _autoScroll.CheckedChanged += (_, _) => ScrollToNewest();
        _timer.Tick += (_, _) => RefreshView();
        _flash.Tick += (_, _) => _address.BackColor =
            _address.BackColor == Color.Gold ? SystemColors.Window : Color.Gold;
        Shown += async (_, _) => { _address.Focus(); await FindAsync(); };
        FormClosing += OnClosing;
    }

    void ShowGraphs()
    {
        if (_graphForm == null || _graphForm.IsDisposed) _graphForm = new GraphForm { Icon = Icon };
        _graphForm.Show();
        if (_graphForm.WindowState == FormWindowState.Minimized) _graphForm.WindowState = FormWindowState.Normal;
        _graphForm.Activate();
        _graphForm.Update(_graphSource?.History() ?? []);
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
        _tempTile.Set(Show(temp, "0", " \u00B0C"), Live(temp, Palette.Teal));

        double? fpga = Read("FPGATEMP");
        _fpgaTile.Set(Show(fpga, "0", " \u00B0C"), Live(fpga, Palette.Teal));

        double? voltsA = Read("+13.8A"), voltsB = Read("+13.8B"), fan = Read("MAINFAN");
        _voltATile.Set(Show(voltsA, "0.00", " V"), Live(voltsA, Palette.Blue));
        _voltBTile.Set(Show(voltsB, "0.00", " V"), Live(voltsB, Palette.Blue));
        _fanTile.Set(Show(fan, "0", " RPM"), Live(fan, Palette.Teal));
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
            _session = await Session.ConnectAsync(host, 4992, _logRoot);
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
        _connect.Enabled = true;
        _mark.Enabled = false;
        _address.Enabled = true;
        _status.Text = $"Disconnected. Logs are in {session.LogDirectory}";
    }

    async void RefreshView()
    {
        var session = _session;
        if (session == null) return;

        var readings = session.Monitor.Meters();
        ShowMeters(readings);
        ShowTiles(readings, session.Monitor.TxState);

        ShowEvents(session.Monitor);
        if (_graphForm is { IsDisposed: false, Visible: true }) _graphForm.Update(session.Monitor.History());

        string tx = session.Monitor.TxState;
        long packets = session.Monitor.MeterPackets;
        // Leave the line alone while the user has text selected in it.
        if (_status.SelectionLength == 0) _status.Text = packets == 0 && DateTime.Now - _connectedAt > TimeSpan.FromSeconds(5)
            ? $"Connected to {_host}, but no meter data. Check that Windows Firewall allows Elenchus."
            : $"Connected to {_host}   TX state: {(tx == "" ? "no report yet" : tx)}   Meter packets: {packets}";

        if (session.Ended) await DisconnectAsync();
    }

    void ShowEvents(RadioMonitor monitor)
    {
        bool added = false;
        foreach (var e in monitor.EventsAfter(_lastEvent))
        {
            AddEventRow(e);
            added = true;
        }
        while (_events.Items.Count > 500) _events.Items.RemoveAt(0);
        if (added) ScrollToNewest();
    }

    void AddEventRow(EventEntry e)
    {
        var item = new ListViewItem(new[] { e.Sequence.ToString(), e.Time.ToString("HH:mm:ss"), e.Severity, e.Text })
            { ToolTipText = e.Text, Tag = e.Time };
        item.BackColor = e.Severity switch
        {
            "fatal" or "error" => Color.MistyRose,
            "warning" => Color.LightYellow,
            "new" => Color.LightCyan,
            "note" => Color.Honeydew,
            _ => SystemColors.Window
        };
        _events.Items.Add(item);   // oldest at the top, newest at the bottom
        _lastEvent = e.Sequence;

        // Flag the entries a note refers to.
        foreach (long number in e.About ?? [])
            foreach (ListViewItem target in _events.Items)
                if (target != item && target.Text == number.ToString())
                    target.SubItems[3].Text += $"   [see note #{e.Sequence}]";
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
            ScrollToNewest();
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
