namespace Elenchus.App;

/// Reads back saved power test reports. No radio is needed.
sealed class PastTestsForm : Form
{
    readonly ListBox _list = new() { Dock = DockStyle.Left, Width = 330, IntegralHeight = false, HorizontalScrollbar = true };
    readonly TextBox _text = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false,
        Font = new Font("Consolas", 9.5f)
    };
    readonly Button _copy = new() { Text = "Copy for the support ticket", AutoSize = true };
    readonly List<string> _files;

    public PastTestsForm(string logRoot)
    {
        Text = "Past power tests";
        ClientSize = new Size(1100, 560);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Padding = new Padding(8);

        _files = TestHistory.All(logRoot);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var folder = new Button { Text = "Open folder", AutoSize = true, Enabled = _files.Count > 0 };
        buttons.Controls.AddRange([_copy, folder]);

        Controls.Add(_text);
        Controls.Add(_list);
        Controls.Add(buttons);

        foreach (string file in _files) _list.Items.Add(Path.GetFileNameWithoutExtension(file).Replace('_', ' '));
        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        _copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_text.Text); _copy.Text = "Copied. Paste it into your ticket."; }
            catch (System.Runtime.InteropServices.ExternalException) { _copy.Text = "Clipboard busy. Press again."; }
        };
        folder.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(TestHistory.Folder(logRoot)) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception e) { MessageBox.Show(this, e.Message, Text); }
        };

        if (_files.Count > 0) _list.SelectedIndex = 0;
        else
        {
            _text.Text = "No power tests have been saved yet.";
            _copy.Enabled = false;
        }
    }

    void ShowSelected()
    {
        if (_list.SelectedIndex < 0) return;
        _copy.Text = "Copy for the support ticket";
        try
        {
            _text.Text = File.ReadAllText(_files[_list.SelectedIndex]).ReplaceLineEndings("\r\n");
            _copy.Enabled = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _text.Text = $"Could not read it: {e.Message}";
            _copy.Enabled = false;
        }
    }
}
