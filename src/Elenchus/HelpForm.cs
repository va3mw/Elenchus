namespace Elenchus.App;

/// A plain, scrollable guide that can stay open beside the main window.
sealed class HelpForm : Form
{
    static readonly string Guide = $"""
        ELENCHUS {AppInfo.Version}

        A read-only diagnostic monitor for FlexRadio SmartSDR radios. It never keys the
        transmitter or changes a radio setting.

        GETTING STARTED
        Type the radio's IP address and press Enter, or press Find radios and pick one.
        Leave Elenchus running next to SmartSDR while you operate.

        TOP BAR
        Open log folder    Shows the saved log files.
        Check for update   Looks for a newer release and installs it if you agree.
        Fix firewall       Adds the Windows Firewall rule needed for meter data.
        Help               This window (or press F1).
        About              Version and author.

        BUTTONS
        Connect            Connects to, or disconnects from, the radio.
        Find radios        Searches your network for radios.
        Mark               Marks this moment in the log. Press it when something looks wrong.
        Graphs             Power, fan speed and temperature over time. Shading = transmitting.
        Key meters only    Hides the less useful meters.
        Auto-scroll events Untick to hold your place while reading.

        THE EVENT LIST
        Every entry is numbered. Each transmission shows its source and antenna, then a
        summary with peak power, SWR, temperatures, fan speed, PA volts and tuner status.
        Hover over a long entry to read all of it.

        NOTES
        Type in the Note box and press Enter. To attach a note to an entry ("I pressed TUNE
        here"), click the entry first. The note is listed under it.

        COPYING
        Select entries (Shift or Ctrl click), then press Ctrl+C or right-click.

        NO METER DATA (readings show n/a)
        Press Fix firewall, approve the Windows prompt, then disconnect and connect again.
        Your network must be set to Private in Windows.

        SHARING LOGS
        Logs can contain your IP addresses, radio serial number, callsign and location.
        Check them before posting them publicly.

        MORE
        {Updater.ProjectPage}
        """.ReplaceLineEndings();

    public HelpForm()
    {
        Text = "Elenchus help";
        ClientSize = new Size(700, 620);
        MinimumSize = new Size(420, 300);
        StartPosition = FormStartPosition.CenterScreen;

        var text = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
            BackColor = Color.White, Font = new Font("Consolas", 9.5f), Text = Guide
        };
        Controls.Add(text);
        Shown += (_, _) => text.Select(0, 0);
    }
}
