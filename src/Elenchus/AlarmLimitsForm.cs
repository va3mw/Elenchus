namespace Elenchus.App;

/// Lets the user choose the percentages for the two power alarms.
sealed class AlarmLimitsForm : Form
{
    readonly NumericUpDown _drop = Box(AlarmLimits.PowerDropPercent);
    readonly NumericUpDown _rise = Box(AlarmLimits.ReflectedRisePercent);

    public int PowerDropPercent => (int)_drop.Value;
    public int ReflectedRisePercent => (int)_rise.Value;

    static NumericUpDown Box(int value) => new() { Minimum = 0, Maximum = 90, Width = 70, Value = Math.Clamp(value, 0, 90) };

    public AlarmLimitsForm()
    {
        Text = "Power alarm limits";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Padding = new Padding(14);

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 3 };
        void Row(string label, NumericUpDown box)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            grid.Controls.Add(box);
            grid.Controls.Add(new Label { Text = "%", AutoSize = true, Anchor = AnchorStyles.Left });
        }
        Row("Alarm when forward power drops by", _drop);
        Row("Alarm when reflected power rises by", _rise);

        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var reset = new Button { Text = $"Reset to {AlarmLimits.Default}%", AutoSize = true };
        reset.Click += (_, _) => _drop.Value = _rise.Value = AlarmLimits.Default;
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([ok, cancel, reset]);

        var layout = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        layout.Controls.AddRange([grid,
            new Label { AutoSize = true, ForeColor = Palette.Grey, Margin = new Padding(3, 8, 3, 0),
                Text = "0 turns an alarm off. Smaller numbers are more sensitive." },
            buttons]);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
