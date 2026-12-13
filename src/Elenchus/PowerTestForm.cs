using System.Globalization;

namespace Elenchus.App;

/// Walks the operator through the power test: confirm the dummy load, then one band at a time.
sealed class PowerTestForm : Form
{
    /// A labelled bar for a live reading.
    sealed class Gauge : Control
    {
        readonly string _title;
        string _text = "-";
        double _share;
        Color _colour = Palette.Grey;

        public Gauge(string title)
        {
            _title = title;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Height = 26;
            Dock = DockStyle.Top;
        }

        public void Set(double? value, double full, string format, Color colour)
        {
            _text = value?.ToString(format, CultureInfo.InvariantCulture) ?? "-";
            _share = value is { } v && full > 0 ? Math.Clamp(v / full, 0, 1) : 0;
            _colour = colour;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int left = Width / 4, right = Width / 5;
            var bar = new Rectangle(left, 4, Math.Max(10, Width - left - right), Height - 8);
            TextRenderer.DrawText(e.Graphics, _title, Font, new Rectangle(0, 0, left, Height), Palette.Navy,
                TextFormatFlags.VerticalCenter);
            using var back = new SolidBrush(Color.Gainsboro);
            using var fill = new SolidBrush(_colour);
            e.Graphics.FillRectangle(back, bar);
            e.Graphics.FillRectangle(fill, bar.X, bar.Y, (int)(bar.Width * _share), bar.Height);
            TextRenderer.DrawText(e.Graphics, _text, Font, new Rectangle(bar.Right + 8, 0, right, Height), Palette.Navy,
                TextFormatFlags.VerticalCenter);
        }
    }

    const string Title = "Power test";

    readonly Session _session;
    readonly IReadOnlyDictionary<string, string> _info;
    readonly int _maximum;

    readonly TextBox _ticket = new() { Width = 160, MaxLength = 40 };
    readonly ComboBox _client = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    readonly ComboBox _antenna = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    readonly TextBox _rating = new() { Width = 80, MaxLength = 5 };
    readonly CheckBox[] _statements;
    readonly TextBox _typed = new() { Width = 90, CharacterCasing = CharacterCasing.Upper };
    readonly CheckBox _practice = new() { Text = "Practice run: change bands but never transmit", AutoSize = true };
    readonly NumericUpDown _lowVolts = new() { DecimalPlaces = 1, Increment = 0.1m, Minimum = 10, Maximum = 14, Value = 13.0m, Width = 70 };
    readonly Button _unlock = new() { Text = "Confirm and continue", AutoSize = true, Enabled = false };
    readonly TableLayoutPanel _setup = new() { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top };

    readonly SteadyListView _bands = new() { Dock = DockStyle.Fill, MultiSelect = false };
    readonly NumericUpDown _frequency = new() { DecimalPlaces = 3, Increment = 0.001m, Minimum = 1.8m, Maximum = 54, Width = 90 };
    readonly Button _test = new() { Text = "Test this band...", AutoSize = true };
    readonly Button _skip = new() { Text = "Skip band", AutoSize = true };
    readonly Button _stop = new() { Text = "STOP (Esc)", Width = 160, Height = 44, Enabled = false };
    readonly Button _write = new() { Text = "Report...", AutoSize = true };
    readonly Label _message = new() { Dock = DockStyle.Top, Height = 40, Font = new Font("Segoe UI", 11, FontStyle.Bold), ForeColor = Palette.Navy };
    readonly Gauge _forward = new("Forward W");
    readonly Gauge _reflected = new("Reflected W");
    readonly Gauge _swr = new("SWR");
    readonly Gauge _volts = new("PA volts");
    readonly Panel _testing = new() { Dock = DockStyle.Fill, Visible = false };

    readonly List<StepResult> _results = new();
    readonly List<string> _skipped = new();
    readonly double[] _mhz = TestBand.All.Select(b => b.Mhz).ToArray();
    PowerTest? _run;
    CancellationTokenSource? _cancel;
    bool _busy, _closeAfter, _restored, _reported;
    DateTime _started;
    string _saved = "";

    public PowerTestForm(Session session)
    {
        _session = session;
        _info = session.State("").Info;
        _maximum = PowerTest.MaximumWatts(_info.GetValueOrDefault("chassis_serial", ""));

        Text = Title;
        ClientSize = new Size(760, Math.Min(860, Screen.PrimaryScreen?.WorkingArea.Height - 60 ?? 860));
        MinimumSize = new Size(700, 640);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        KeyPreview = true;
        Padding = new Padding(12);

        var heading = new Label
        {
            Dock = DockStyle.Top, Height = _maximum == 500 ? 86 : 62, BackColor = Palette.Red, ForeColor = Color.White,
            Font = new Font("Segoe UI", 11, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter,
            Text = $"THIS TEST TRANSMITS UP TO {_maximum} W. USE A DUMMY LOAD ONLY.\n" +
                   (_maximum == 500 ? "AURORA: TUNE 100 IS 500 WATTS.\n" : "") +
                   $"{_info.GetValueOrDefault("model", "model unknown")}   serial {_info.GetValueOrDefault("chassis_serial", "unknown")}   " +
                   $"{_info.GetValueOrDefault("callsign", "")}  {_info.GetValueOrDefault("name", "")}"
        };

        _statements =
        [
            Statement("A dummy load, not an antenna, is connected to that port, with nothing in between."),
            Statement($"The dummy load can take {_maximum} W for at least 10 seconds."),
            Statement("Any external amplifier is off or disconnected."),
            Statement("I am at the radio, or can stop it or switch it off at once.")
        ];
        _antenna.Items.AddRange(["ANT1", "ANT2"]);

        void Row(string label, Control control)
        {
            _setup.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            _setup.Controls.Add(control);
        }
        void Wide(Control control)
        {
            _setup.Controls.Add(control);
            _setup.SetColumnSpan(control, 2);
        }
        Row("Support ticket number", _ticket);
        Row("SmartSDR or Maestro to work with", _client);
        Row("Antenna port with the dummy load", _antenna);
        Row("Dummy load rating (watts)", _rating);
        foreach (var statement in _statements) Wide(statement);
        Row("Type the antenna port to confirm (ANT1)", _typed);
        if (_maximum == 100) Row("Flag DC voltage under load below (V)", _lowVolts);
        Wide(_practice);
        Wide(_unlock);

        foreach (var (name, width) in new[] { ("Band", 70), ("MHz", 80), ("Setting 10", 260), ("Setting 100", 260) })
            _bands.Columns.Add(name, width);
        for (int i = 0; i < TestBand.All.Length; i++)
            _bands.Items.Add(new ListViewItem(new[] { TestBand.All[i].Name, Mhz(_mhz[i]), "", "" }));

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        _stop.BackColor = Palette.Red;
        _stop.ForeColor = Color.White;
        _stop.Font = new Font("Segoe UI", 13, FontStyle.Bold);
        _stop.FlatStyle = FlatStyle.Flat;
        buttons.Controls.AddRange([new Label { Text = "MHz", AutoSize = true, Margin = new Padding(3, 8, 3, 0) },
            _frequency, _test, _skip, _stop, _write]);

        var gauges = new Panel { Dock = DockStyle.Bottom, Height = 108 };
        if (_maximum == 100) gauges.Controls.Add(_volts);   // Aurora has no valid PA voltage reading
        gauges.Controls.AddRange([_swr, _reflected, _forward]);   // docked in reverse order

        _testing.Controls.Add(_bands);
        _testing.Controls.Add(_message);
        _testing.Controls.Add(gauges);
        _testing.Controls.Add(buttons);

        Controls.Add(_testing);
        Controls.Add(_setup);
        Controls.Add(heading);

        _ticket.TextChanged += (_, _) => CheckSetup();
        _client.SelectedIndexChanged += (_, _) => CheckSetup();
        _antenna.SelectedIndexChanged += (_, _) => CheckSetup();
        _rating.TextChanged += (_, _) => CheckSetup();
        _typed.TextChanged += (_, _) => CheckSetup();
        _unlock.Click += async (_, _) => await UnlockAsync();
        _bands.SelectedIndexChanged += (_, _) => { if (Selected >= 0) _frequency.Value = (decimal)_mhz[Selected]; };
        _frequency.ValueChanged += (_, _) =>
        {
            if (Selected < 0) return;
            _mhz[Selected] = (double)_frequency.Value;
            _bands.Items[Selected].SubItems[1].Text = Mhz(_mhz[Selected]);
        };
        _test.Click += async (_, _) => await TestBandAsync();
        _skip.Click += (_, _) => Skip();
        _stop.Click += (_, _) => _cancel?.Cancel();
        _write.Click += (_, _) => ShowReport();
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { _cancel?.Cancel(); e.Handled = true; } };
        Shown += async (_, _) => await FindClientsAsync();
        FormClosing += OnClosing;
    }

    static string Mhz(double mhz) => mhz.ToString("0.000", CultureInfo.InvariantCulture);

    CheckBox Statement(string text)
    {
        var box = new CheckBox { Text = text, AutoSize = true };
        box.CheckedChanged += (_, _) => CheckSetup();
        return box;
    }

    int Selected => _bands.SelectedIndices.Count == 0 ? -1 : _bands.SelectedIndices[0];

    async Task FindClientsAsync()
    {
        for (int i = 0; i < 20 && _session.GuiClients().Count == 0; i++) await Task.Delay(100);
        if (IsDisposed) return;
        _client.Items.Clear();
        foreach (var client in _session.GuiClients()) _client.Items.Add(client);
        if (_client.Items.Count == 1) _client.SelectedIndex = 0;
        if (_client.Items.Count == 0)
            MessageBox.Show(this, "No SmartSDR or Maestro session was found on this radio. Start one, then open Power test again.", Title);
    }

    int Rating => int.TryParse(_rating.Text.Trim(), out int watts) ? watts : 0;

    void CheckSetup() => _unlock.Enabled = _ticket.Text.Trim() != "" && _client.SelectedItem != null
        && _antenna.SelectedItem != null && Rating >= _maximum && _statements.All(s => s.Checked)
        && _typed.Text.Trim() == (string)_antenna.SelectedItem
        && _info.ContainsKey("chassis_serial");

    async Task UnlockAsync()
    {
        _setup.Enabled = false;
        try
        {
            _run = new PowerTest(_session, (GuiClient)_client.SelectedItem!, (string)_antenna.SelectedItem!) { Practice = _practice.Checked };
            if (await _run.BindAsync() is { } problem)
            {
                MessageBox.Show(this, problem, Title);
                _setup.Enabled = true;
                return;
            }
            _started = DateTime.Now;
            _setup.Visible = false;
            _testing.Visible = true;
            _bands.Items[0].Selected = true;
            Say(_run.Practice ? "Practice run. Pick a band and press Test this band." : "Pick a band and press Test this band.");
        }
        catch (Exception e) when (Expected(e))
        {
            MessageBox.Show(this, $"Lost the radio: {e.Message}", Title);
            _setup.Enabled = true;
        }
    }

    static bool Expected(Exception e) => e is IOException or ObjectDisposedException or OperationCanceledException
        or InvalidOperationException or System.Net.Sockets.SocketException;

    void Say(string text) => _message.Text = text;

    void Busy(bool busy)
    {
        _busy = busy;
        _stop.Enabled = busy;
        _test.Enabled = _skip.Enabled = _write.Enabled = _bands.Enabled = _frequency.Enabled = !busy;
    }

    int Watts(int setting) => setting * _maximum / 100;

    async Task TestBandAsync()
    {
        int index = Selected;
        if (index < 0 || _run == null || _busy) return;
        var band = TestBand.All[index];
        double mhz = _mhz[index];
        Busy(true);
        _cancel = new CancellationTokenSource();
        try
        {
            Say($"Changing to {band.Name}...");
            if (await _run.PrepareAsync(mhz) is { } problem) { Say(problem); return; }
            if (_cancel.IsCancellationRequested) { Say("Stopped."); return; }

            var answer = MessageBox.Show(this,
                $"The radio is on {Mhz(mhz)} MHz ({band.Name}), transmitting on {_run.Antenna}.\n\n" +
                (_run.Practice ? "Practice run: nothing will be transmitted.\n\n"
                    : $"It will send {_run.Seconds} s at setting {PowerTest.LowSetting} (about {Watts(PowerTest.LowSetting)} W), " +
                      $"then {_run.Seconds} s at setting {PowerTest.HighSetting} (about {Watts(PowerTest.HighSetting)} W).\n\n") +
                $"Is the dummy load connected to {_run.Antenna}, and is it safe to continue?",
                $"{Title}: {band.Name}", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) { Say("Not transmitted."); return; }

            _results.RemoveAll(r => r.Band == band.Name);
            _skipped.Remove(band.Name);
            _bands.Items[index].SubItems[2].Text = _bands.Items[index].SubItems[3].Text = "";
            _bands.Items[index].BackColor = SystemColors.Window;
            _reported = false;

            var progress = new Progress<(RadioState State, double SecondsLeft)>(p => Show(p.State, p.SecondsLeft, band));
            bool passed = true;
            foreach (var (setting, column) in new[] { (PowerTest.LowSetting, 2), (PowerTest.HighSetting, 3) })
            {
                if (!passed) { _bands.Items[index].SubItems[column].Text = "not run"; continue; }
                if (column == 3 && !_run.Practice)
                {
                    Say($"{band.Name}: pausing before setting {setting}...");
                    await Task.Delay(3000, _cancel.Token);
                }
                Say($"{band.Name}: setting {setting}...");
                var result = await _run.RunAsync(band, mhz, setting, progress, _cancel.Token);
                _results.Add(result);
                _bands.Items[index].SubItems[column].Text = Describe(result);
                passed = result.Passed || result.Outcome == "PRACTICE";
                Save();
                if (result.Outcome == "SWR RISING")
                    MessageBox.Show(this, result.Detail, Title, MessageBoxButtons.OK, MessageBoxIcon.Stop);
                if (result.Outcome == "STILL TRANSMITTING")
                    MessageBox.Show(this, result.Detail, Title, MessageBoxButtons.OK, MessageBoxIcon.Stop);
            }
            _bands.Items[index].BackColor = passed ? Color.Honeydew : Color.MistyRose;
            Say(passed ? $"{band.Name} done. Pick the next band."
                : _run.Ended ? "Test ended: SWR rose. Check the dummy load. Press Report."
                : $"{band.Name} stopped: {_results[^1].Detail}");
            if (passed && index + 1 < TestBand.All.Length) _bands.Items[index + 1].Selected = true;
        }
        catch (OperationCanceledException) { Say("Stopped."); }
        catch (Exception e) when (Expected(e))
        {
            Say("Lost the radio.");
            MessageBox.Show(this, $"Lost the connection to the radio: {e.Message}\n\nMake sure it is not still transmitting.",
                Title, MessageBoxButtons.OK, MessageBoxIcon.Stop);
        }
        finally
        {
            try { await _run.RestoreTunePowerAsync(); }
            catch (Exception e) when (Expected(e)) { Say("Check the TUNE power setting before using TUNE."); }
            _cancel.Dispose();
            _cancel = null;
            Busy(false);
            if (_run.Ended) _test.Enabled = _skip.Enabled = false;
            if (_closeAfter) { _closeAfter = false; Close(); }
        }
    }

    string Describe(StepResult r)
    {
        if (r.Forward == null) return r.Outcome;
        string text = string.Create(CultureInfo.InvariantCulture, $"{r.Forward:0} W, SWR {r.Swr:0.00}");
        if (_maximum == 100) text += string.Create(CultureInfo.InvariantCulture, $", {r.LowestVolts:0.00} V");
        if (_maximum == 100 && r.LowestVolts < (double)_lowVolts.Value) text += " LOW";
        return r.Passed ? text : $"{r.Outcome}: {text}";
    }

    void Show(RadioState s, double secondsLeft, TestBand band)
    {
        _forward.Set(s.Forward, _maximum * 1.2, "0.0", Palette.Green);
        _reflected.Set(s.Reflected, _maximum * 0.1, "0.00", Palette.Amber);
        _swr.Set(s.Swr, 3, "0.00", s.Swr >= PowerTest.SwrLimit ? Palette.Red : s.Swr >= 1.5 ? Palette.Amber : Palette.Green);
        bool low = _maximum == 100 && s.PaVolts < (double)_lowVolts.Value;
        if (_maximum == 100) _volts.Set(s.PaVolts, 16, "0.00", low ? Palette.Red : Palette.Blue);
        if (_busy) Say($"TRANSMITTING on {band.Name}: {Math.Ceiling(secondsLeft):0} s left");
    }

    void Skip()
    {
        int index = Selected;
        if (index < 0 || _busy) return;
        string name = TestBand.All[index].Name;
        _results.RemoveAll(r => r.Band == name);
        if (!_skipped.Contains(name)) _skipped.Add(name);
        _bands.Items[index].SubItems[2].Text = "skipped";
        _bands.Items[index].SubItems[3].Text = "";
        _bands.Items[index].BackColor = SystemColors.Window;
        _reported = false;
        if (_results.Count > 0) Save();
        if (index + 1 < TestBand.All.Length) _bands.Items[index + 1].Selected = true;
    }

    string ReportText()
    {
        var details = new TestReportDetails(_ticket.Text.Trim(), _run!.Antenna, Rating, _maximum, (double)_lowVolts.Value, _run.Practice);
        return TestReport.Write(details, _info, AppInfo.Version, _started, _results, _skipped);
    }

    /// Kept up to date after every band, so a test can be read again even if this window or the
    /// program closes unexpectedly.
    void Save()
    {
        if (_run == null) return;
        string logRoot = Path.GetDirectoryName(_session.LogDirectory)!;
        string file = TestHistory.FileFor(logRoot, _started, _info.GetValueOrDefault("chassis_serial", ""), _run.Practice);
        try { TestHistory.Save(file, ReportText()); _saved = file; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _saved = "";
            Say($"Could not save the report: {e.Message}");
        }
    }

    void ShowReport()
    {
        if (_run == null) return;
        Save();
        string text = ReportText();

        using var form = new Form
        {
            Text = "Power test report", ClientSize = new Size(860, 520), StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, Icon = Icon, Padding = new Padding(8)
        };
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new Font("Consolas", 9.5f), Text = text.ReplaceLineEndings("\r\n")
        };
        var copy = new Button { Text = "Copy for the support ticket", AutoSize = true, Dock = DockStyle.Bottom };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(box.Text); copy.Text = "Copied. Paste it into your ticket."; }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Text = "Clipboard busy. Press again."; }
        };
        var saved = new Label { Dock = DockStyle.Bottom, AutoSize = true, Text = _saved == "" ? "Could not save a copy." : $"Saved as {_saved}" };
        form.Controls.Add(box);
        form.Controls.Add(saved);
        form.Controls.Add(copy);
        form.Shown += (_, _) => { box.Select(0, 0); copy.Focus(); };
        form.ShowDialog(this);
        _reported = true;
    }

    async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_busy)
        {
            // Stop transmitting first; the window closes once the radio is back in receive.
            e.Cancel = true;
            _closeAfter = true;
            _cancel?.Cancel();
            return;
        }
        if (_run == null || _restored) return;
        if (!_reported && _results.Count > 0 &&
            MessageBox.Show(this, "Close without opening the report?", Title, MessageBoxButtons.YesNo) != DialogResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        e.Cancel = true;
        _restored = true;
        try { await _run.RestoreAsync(); }
        catch (Exception ex) when (Expected(ex)) { }
        await Task.Yield();   // never close from inside the closing event itself
        if (_results.Count > 0 || _skipped.Count > 0)
            MessageBox.Show(this, "Before operating: check your transmit antenna, turn the antenna tuner back on, " +
                "and reconnect your antenna if you moved cables.", Title);
        Close();
    }
}
