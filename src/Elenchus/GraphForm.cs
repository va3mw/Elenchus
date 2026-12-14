using System.Drawing.Drawing2D;
using System.Globalization;

namespace Elenchus.App;

/// Pop-out trend graphs for RF power, fan speed and temperatures, with transmit periods shaded.
sealed class GraphForm : Form
{
    sealed class Plot : Control
    {
        public Trace[] Traces { get; }
        public Plot(Trace[] traces) { Traces = traces; DoubleBuffered = true; ResizeRedraw = true; Dock = DockStyle.Fill; BackColor = Color.White; }
    }

    /// Alarm is the letter that marks this graph in HistoryPoint.Alarm.
    record Trace(string Title, string Unit, double MinSpan, Color Colour, Func<HistoryPoint, double?> Value, char Alarm = ' ');

    const string Degrees = "degrees";   // shown in whichever temperature unit is chosen

    /// Page 1: power and microphone level.
    static readonly Trace[] PowerTraces =
    [
        new("Forward power", "W", 10, Palette.Green, p => p.Forward, 'F'),
        new("Reflected power", "W", 1, Palette.Amber, p => p.Reflected, 'R'),
        new("Mic level", "dBFS", 20, Palette.Blue, p => p.Mic),
        new("Mic peak", "dBFS", 20, Palette.Purple, p => p.MicPeak, 'M'),
    ];

    /// Page 2: fan speed and temperatures.
    static readonly Trace[] FanTraces =
    [
        new("Main fan", "RPM", 200, Palette.Blue, p => p.Fan),
        new("FPGA temp", Degrees, 10, Palette.Purple, p => p.Fpga),
        new("PA temp", Degrees, 10, Palette.Red, p => p.Pa),
    ];

    readonly Plot[] _plots = [new(PowerTraces), new(FanTraces)];
    readonly TabControl _pages = new()
    {
        Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed, SizeMode = TabSizeMode.Fixed,
        ItemSize = new Size(230, 32), Padding = new Point(12, 4), Font = new Font("Segoe UI", 10, FontStyle.Bold)
    };
    static readonly Color[] TabColours = [Palette.Green, Palette.Blue];
    readonly ComboBox _span = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    List<HistoryPoint> _points = [];
    List<FaultMark> _faults = [];

    public GraphForm()
    {
        Text = "Elenchus: graphs";
        ClientSize = new Size(760, Math.Min(900, Screen.PrimaryScreen?.WorkingArea.Height - 60 ?? 900));
        MinimumSize = new Size(460, 560);
        StartPosition = FormStartPosition.CenterScreen;

        _span.Items.AddRange(["5 minutes", "15 minutes", "60 minutes"]);
        _span.SelectedIndex = 0;
        _span.SelectedIndexChanged += (_, _) => InvalidatePlots();

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        bar.Controls.Add(new Label { Text = "Show last:", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
        bar.Controls.Add(_span);
        bar.Controls.Add(new Label { Text = "Shaded = transmitting     Red line with a # number = fault (log entry)     Red flag = power or mic overdrive alarm", AutoSize = true, Margin = new Padding(16, 8, 3, 0) });

        string[] names = ["Power and mic", "Fan and temperatures"];
        for (int i = 0; i < _plots.Length; i++)
        {
            _plots[i].Paint += Draw;
            var page = new TabPage(names[i]) { Padding = new Padding(0) };
            page.Controls.Add(_plots[i]);
            _pages.TabPages.Add(page);
        }
        _pages.DrawItem += DrawTab;
        Controls.Add(_pages);
        Controls.Add(bar);
    }

    public void ShowHistory(List<HistoryPoint> points, List<FaultMark> faults)
    {
        _points = points;
        _faults = faults;
        InvalidatePlots();
    }

    /// Each page's tab has its own colour: solid with white text when selected, a pale tint with dark text otherwise.
    void DrawTab(object? sender, DrawItemEventArgs e)
    {
        bool selected = e.Index == _pages.SelectedIndex;
        var colour = TabColours[e.Index % TabColours.Length];
        var fill = selected ? colour : Color.FromArgb(Math.Min(255, colour.R / 4 + 190), Math.Min(255, colour.G / 4 + 190), Math.Min(255, colour.B / 4 + 190));
        using (var brush = new SolidBrush(fill)) e.Graphics.FillRectangle(brush, e.Bounds);
        TextRenderer.DrawText(e.Graphics, _pages.TabPages[e.Index].Text, _pages.Font, e.Bounds,
            selected ? Color.White : Palette.Navy, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    void InvalidatePlots() { foreach (var plot in _plots) plot.Invalidate(); }

    void Draw(object? sender, PaintEventArgs e)
    {
        var plot = (Plot)sender!;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_points.Count == 0)
        {
            TextRenderer.DrawText(g, "No data yet. Connect to a radio.", Font, plot.ClientRectangle, Palette.Grey,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        var span = TimeSpan.FromMinutes(_span.SelectedIndex switch { 1 => 15, 2 => 60, _ => 5 });
        var end = _points[^1].Time;
        var start = end - span;
        var shown = _points.Where(p => p.Time >= start).ToList();

        float height = plot.ClientSize.Height / (float)plot.Traces.Length;
        for (int i = 0; i < plot.Traces.Length; i++)
            DrawTrace(g, plot, plot.Traces[i], shown, start, span, i * height, height);
        DrawFaults(g, plot, start, span);
    }

    /// A red line down all the graphs at each fault, labelled with its log entry number.
    /// Faults that land close together share one line and one label.
    void DrawFaults(Graphics g, Plot plot, DateTime start, TimeSpan span)
    {
        float left = 62, width = Math.Max(10, plot.ClientSize.Width - 76);
        float X(DateTime t) => left + (float)((t - start).TotalSeconds / span.TotalSeconds) * width;

        var groups = new List<(float X, List<long> Numbers)>();
        foreach (var fault in _faults.Where(f => f.Time >= start && f.Time <= start + span))
        {
            float x = X(fault.Time);
            if (groups.Count > 0 && x - groups[^1].X < 8) groups[^1].Numbers.Add(fault.Number);
            else groups.Add((x, [fault.Number]));
        }

        using var line = new Pen(Palette.Red, 2);
        using var fill = new SolidBrush(Palette.Red);
        using var bold = new Font(Font, FontStyle.Bold);
        foreach (var (x, numbers) in groups)
        {
            g.DrawLine(line, x, 0, x, plot.ClientSize.Height);
            string label = numbers.Count <= 3 ? string.Join(" ", numbers.Select(n => "#" + n)) : $"#{numbers[0]} +{numbers.Count - 1}";
            var size = g.MeasureString(label, bold);
            float boxLeft = Math.Min(x + 3, plot.ClientSize.Width - size.Width - 2);
            g.FillRectangle(fill, boxLeft, 1, size.Width, size.Height);
            g.DrawString(label, bold, Brushes.White, boxLeft, 1);
        }
    }

    void DrawTrace(Graphics g, Plot plot, Trace trace, List<HistoryPoint> points, DateTime start, TimeSpan span, float top, float height)
    {
        var area = new RectangleF(62, top + 24, Math.Max(10, plot.ClientSize.Width - 76), Math.Max(10, height - 44));
        bool temperature = trace.Unit == Degrees;
        double? Value(HistoryPoint p) => trace.Value(p) is { } v ? temperature ? Temperature.Chosen(v) : v : null;
        var values = points.Select(Value).OfType<double>().ToList();
        string title = $"{trace.Title} ({(temperature ? "°" + Temperature.Letter : trace.Unit)})";
        string Number(double v) => v.ToString(trace.Unit == "RPM" ? "0" : "0.0", CultureInfo.InvariantCulture);
        if (values.Count > 0)
        {
            double? now = Value(points[^1]);
            title += $"   now {(now is { } n ? Number(n) : "n/a")}   min {Number(values.Min())}   max {Number(values.Max())}";
        }
        using var bold = new Font(Font, FontStyle.Bold);
        using var text = new SolidBrush(Palette.Navy);
        g.DrawString(title, bold, text, area.Left, top + 4);

        float X(DateTime t) => area.Left + (float)((t - start).TotalSeconds / span.TotalSeconds) * area.Width;

        using var shade = new SolidBrush(Color.FromArgb(255, 236, 190));
        float second = (float)(area.Width / span.TotalSeconds);
        foreach (var p in points.Where(p => p.Tx))
        {
            float left = Math.Max(area.Left, X(p.Time) - second);
            g.FillRectangle(shade, left, area.Top, Math.Max(1, X(p.Time) - left), area.Height);
        }

        using var grid = new Pen(Color.Gainsboro);
        g.DrawRectangle(grid, area.X, area.Y, area.Width, area.Height);
        g.DrawString(start.ToString("HH:mm:ss"), Font, text, area.Left, area.Bottom + 2);
        string last = (start + span).ToString("HH:mm:ss");
        g.DrawString(last, Font, text, area.Right - g.MeasureString(last, Font).Width, area.Bottom + 2);

        if (values.Count == 0)
        {
            g.DrawString("not reported by this radio", Font, text, area.Left + 8, area.Top + 6);
            return;
        }

        // Keep a minimum range so that tiny changes do not look dramatic.
        double middle = (values.Min() + values.Max()) / 2;
        double range = Math.Max(temperature && Temperature.Fahrenheit ? trace.MinSpan * 1.8 : trace.MinSpan, (values.Max() - values.Min()) * 1.2);
        double low = values.Min() >= 0 ? Math.Max(0, middle - range / 2) : middle - range / 2;
        double high = low + range;
        float Y(double v) => area.Bottom - (float)((v - low) / (high - low)) * area.Height;

        foreach (double mark in new[] { low, (low + high) / 2, high })
        {
            g.DrawLine(grid, area.Left, Y(mark), area.Right, Y(mark));
            string label = Number(mark);
            g.DrawString(label, Font, text, area.Left - 4 - g.MeasureString(label, Font).Width, Y(mark) - Font.Height / 2f);
        }

        using var pen = new Pen(trace.Colour, 2);
        var line = new List<PointF>();
        void Flush()
        {
            if (line.Count > 1) g.DrawLines(pen, line.ToArray());
            line.Clear();
        }
        foreach (var p in points)
        {
            if (Value(p) is { } v) line.Add(new PointF(X(p.Time), Y(v)));
            else Flush();
        }
        Flush();

        using var alarm = new Pen(Palette.Red, 2);
        using var flag = new SolidBrush(Palette.Red);
        foreach (var p in points.Where(p => p.Alarm.Contains(trace.Alarm)))
        {
            float x = Math.Clamp(X(p.Time), area.Left, area.Right);
            g.DrawLine(alarm, x, area.Top, x, area.Bottom);
            g.FillPolygon(flag, [new PointF(x - 6, area.Top - 8), new PointF(x + 6, area.Top - 8), new PointF(x, area.Top + 2)]);
        }
    }
}
