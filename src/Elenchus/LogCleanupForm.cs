using System.Diagnostics;

namespace Elenchus.App;

/// Asks what to do with old logs: zip them into the archive folder, delete them, or leave them.
sealed class LogCleanupForm : Form
{
    static readonly int[] Ages = [1, 7, LogCleanup.KeepDays, 90];

    readonly string _root;
    readonly string? _inUse;
    readonly Label _total = new() { AutoSize = true };
    readonly Label _match = new() { AutoSize = true };
    readonly ComboBox _age = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    readonly Button _zip = new() { Text = "Zip them", AutoSize = true };
    readonly Button _delete = new() { Text = "Delete them", AutoSize = true };
    readonly Button _folder = new() { Text = "Open log folder", AutoSize = true };
    readonly Button _close = new() { Text = "Not now", AutoSize = true, DialogResult = DialogResult.Cancel };
    List<SessionLog> _chosen = new();
    bool _busy;

    public LogCleanupForm(string root, string? inUse)
    {
        _root = root;
        _inUse = inUse;
        Text = "Clean up logs";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Padding = new Padding(14);

        var pick = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 6) };
        pick.Controls.Add(new Label { Text = "Logs older than:", AutoSize = true, Margin = new Padding(3, 7, 3, 0) });
        pick.Controls.Add(_age);
        foreach (int days in Ages) _age.Items.Add(days == 1 ? "1 day" : $"{days} days");

        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([_zip, _delete, _folder, _close]);

        var layout = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        layout.Controls.AddRange([_total, pick, _match,
            new Label { AutoSize = true, ForeColor = Palette.Grey, Margin = new Padding(3, 8, 3, 0),
                Text = "Zipped logs go to the archive folder and are usually much smaller." },
            buttons]);
        Controls.Add(layout);
        CancelButton = _close;

        // Start at 30 days, or at the longest age that finds something.
        var sessions = LogCleanup.Sessions(root);
        int start = Array.IndexOf(Ages, LogCleanup.KeepDays);
        while (start > 0 && LogCleanup.Older(sessions, Ages[start], inUse).Count == 0) start--;
        _age.SelectedIndexChanged += (_, _) => Count();
        _age.SelectedIndex = start;

        _zip.Click += async (_, _) => await RunAsync("Zipped", s => LogCleanup.Zip(s, _root));
        _delete.Click += async (_, _) =>
        {
            var answer = MessageBox.Show(this,
                $"Permanently delete {_chosen.Count} session log(s)? This cannot be undone. Zipped archives are kept.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer == DialogResult.Yes) await RunAsync("Deleted", LogCleanup.Delete);
        };
        _folder.Click += (_, _) =>
        {
            Directory.CreateDirectory(_root);
            Process.Start(new ProcessStartInfo(_root) { UseShellExecute = true });
        };
        FormClosing += (_, e) => e.Cancel = _busy;
    }

    void Count()
    {
        var sessions = LogCleanup.Sessions(_root);
        _total.Text = $"Your logs take {LogCleanup.Size(LogCleanup.TotalBytes(_root))}.";
        _chosen = LogCleanup.Older(sessions, Ages[_age.SelectedIndex], _inUse);
        _match.Text = _chosen.Count == 0 ? "Nothing is that old."
            : $"{_chosen.Count} session log(s), {LogCleanup.Size(_chosen.Sum(s => s.Bytes))}.";
        _zip.Enabled = _delete.Enabled = _chosen.Count > 0;
    }

    async Task RunAsync(string done, Action<SessionLog> action)
    {
        _busy = true;
        _zip.Enabled = _delete.Enabled = _close.Enabled = _age.Enabled = false;
        _match.Text = "Working...";
        var sessions = _chosen;
        int worked = 0;
        string? problem = null;
        await Task.Run(() =>
        {
            foreach (var session in sessions)
            {
                try { action(session); worked++; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { problem = e.Message; }
            }
        });
        _busy = false;
        _close.Enabled = _age.Enabled = true;
        _close.Text = "Close";
        Count();
        MessageBox.Show(this, $"{done} {worked} of {sessions.Count} session log(s)." +
            (problem == null ? "" : $"\n\nThe rest were left as they were: {problem}"), Text);
    }
}
