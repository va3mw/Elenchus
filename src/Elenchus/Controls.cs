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

    /// Raised after a copy, with the number of rows copied and the number in the list.
    public event Action<int, int>? Copied;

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
        try
        {
            Clipboard.SetDataObject(string.Join(Environment.NewLine, lines), true, 5, 100);
            Copied?.Invoke(rows.Count, Items.Count);
        }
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
