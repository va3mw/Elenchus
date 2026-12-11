using System.Diagnostics;

namespace Elenchus.App;

/// Shows exactly what will be reported, lets the user edit it, then opens it as a GitHub issue.
/// Nothing is sent by this program: the user submits it on GitHub.
sealed class ReportForm : Form
{
    readonly TextBox _text = new()
    {
        Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false,
        Font = new Font("Consolas", 9.5f)
    };

    public ReportForm(string title, string body)
    {
        Text = "Report new codes";
        ClientSize = new Size(760, 520);
        MinimumSize = new Size(520, 360);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Padding = new Padding(10);

        var intro = new Label
        {
            Dock = DockStyle.Top, Height = 62,
            Text = "This becomes a public issue on GitHub under your account. Check it, and delete anything " +
                   "you would rather not share.\nNothing is sent until you press the Create button on GitHub " +
                   "(you need a free GitHub account)."
        };
        _text.Text = body.ReplaceLineEndings("\r\n");

        var open = new Button { Text = "Open on GitHub", AutoSize = true };
        var copy = new Button { Text = "Copy text", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0)
        };
        buttons.Controls.AddRange([cancel, open, copy]);

        Controls.Add(_text);
        Controls.Add(intro);
        Controls.Add(buttons);
        CancelButton = cancel;

        copy.Click += (_, _) => Copy();
        open.Click += (_, _) => Open(title);
        Shown += (_, _) => { _text.Select(0, 0); open.Focus(); };
    }

    bool Copy()
    {
        try { Clipboard.SetText(_text.Text == "" ? " " : _text.Text); return true; }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show(this, "The clipboard is busy. Please try again.", Text);
            return false;
        }
    }

    void Open(string title)
    {
        string address = Report.Address(title, _text.Text);
        if (address.Length > Report.LongestAddress)
        {
            if (!Copy()) return;
            address = Report.Address(title, "(Paste the report here with Ctrl+V.)");
            MessageBox.Show(this, "The report is too long to pass to GitHub, so it has been copied. " +
                "Paste it into the page that opens.", Text);
        }
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
            Close();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            MessageBox.Show(this, $"Could not open the browser: {e.Message}", Text);
        }
    }
}
