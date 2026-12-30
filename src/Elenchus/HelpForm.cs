using System.Diagnostics;

namespace Elenchus.App;

/// A formatted, scrollable guide that can stay open beside the main window.
sealed class HelpForm : Form
{
    readonly RichTextBox _page = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None,
        BackColor = Color.White, ScrollBars = RichTextBoxScrollBars.Vertical, DetectUrls = true
    };
    readonly Font _title = new("Segoe UI", 20, FontStyle.Bold);
    readonly Font _heading = new("Segoe UI Semibold", 12.5f, FontStyle.Bold);
    readonly Font _body = new("Segoe UI", 10);
    readonly Font _bold = new("Segoe UI", 10, FontStyle.Bold);
    readonly Font _small = new("Segoe UI", 5);

    public HelpForm()
    {
        Text = "Elenchus help";
        ClientSize = new Size(720, 700);
        MinimumSize = new Size(460, 360);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        Padding = new Padding(24, 16, 8, 8);
        Controls.Add(_page);

        // Only the project page is ever opened.
        _page.LinkClicked += (_, e) =>
        {
            if (e.LinkText == Updater.ProjectPage)
                Process.Start(new ProcessStartInfo(Updater.ProjectPage) { UseShellExecute = true });
        };
        Load += (_, _) => Write();   // formatting is applied once the text box exists
        Shown += (_, _) => { _page.Select(0, 0); _page.ScrollToCaret(); };
    }

    void Write()
    {
        Line("Elenchus", _title, Palette.Navy);
        Line($"FlexRadio diagnostics, version {AppInfo.Version}", _body, Palette.Grey);

        Heading("Who is Elenchus?");
        Paragraph("Not a who, but a what. Elenchus (in Greek, elenkhos) means testing or cross-examination. " +
              "It is the name for the way Socrates questions people in Plato's dialogues: he keeps asking, " +
              "compares the answers, and goes on until the weak point shows.");
        Paragraph("This program does the same with your radio. It watches everything the radio reports and " +
              "keeps the evidence, so that when something goes wrong you can see what led up to it. " +
              "It only listens, except for the Power test, which you start and confirm yourself.");

        Heading("Getting started");
        Paragraph("Type the radio's IP address and press Enter, or press Find radios and pick one from the " +
              "list. Then leave Elenchus running next to SmartSDR while you operate.");

        Heading("Top bar");
        Item("Power test", "Tests output on each band into a dummy load and writes a report for support.");
        Item("Past tests", "Reads back saved power test reports. No radio is needed.");
        Item("Open log folder", "Shows the saved log files.");
        Item("Check for update", "Looks for a newer release and installs it if you agree.");
        Item("Fix firewall", "Adds the Windows Firewall rule needed for meter data.");
        Item("Report new codes", "Sends codes Elenchus does not know to the author, as a GitHub issue.");
        Item("Help", "A menu: this guide (F1), temperature units, alarm limits, log cleanup, install, remove and About.");

        Heading("Installing it");
        Paragraph("Help, then Install on this computer, copies Elenchus to your Windows account and adds a " +
              "desktop shortcut and a VA3MW Tools folder in the Start menu. No administrator rights are needed. " +
              "To remove it, use Help, the Start menu's Uninstall Elenchus, or Windows' list of installed apps.");

        Heading("Main window");
        Item("Connect", "Connects to, or disconnects from, the radio.");
        Item("Find radios", "Searches your network for radios.");
        Item("Mark", "Marks this moment in the log. Press it when something looks wrong.");
        Item("Graphs", "Power, fan speed and temperatures over time. Shading means transmitting.");
        Item("Key meters only", "Hides the less useful meters.");
        Item("Auto-scroll events", "Untick to hold your place while reading.");

        Heading("Internet flags");
        Paragraph("This row shows whether the radio says it can reach the internet and SmartLink. Green is as " +
              "expected, red is not, and grey is not known. The first box compares them: MISMATCH means the " +
              "discovery broadcast and the radio's own status disagree, OFFLINE means the radio is not " +
              "connected to SmartLink, and PARTIAL means this PC does not hear the radio's broadcast, which is " +
              "normal when it is on another network. Changes are logged.");

        Heading("The event list");
        Paragraph("Every entry is numbered. Each transmission shows its source and antenna, then a summary " +
              "with peak power, SWR, temperatures, fan speed, PA volts and tuner status. Hover over a " +
              "long entry to read all of it.");

        Heading("Power test (this one transmits)");
        Paragraph("Only into a dummy load rated for the radio's full power: 500 W for Aurora, otherwise 100 W. " +
              "Enter your ticket number, confirm the load and its antenna port, then test one band at a time. " +
              "Each band is a 10 second carrier at TUNE setting 10, then 100 if the first was good.");
        Paragraph("The whole test ends if SWR rises by 0.3 or more, since that suggests the dummy load is failing. " +
              "STOP or the Esc key ends a transmission. Be able to switch the radio off as a last resort. " +
              "Try a Practice run first: it moves the radio but never transmits. Afterwards, check your " +
              "transmit antenna and turn the antenna tuner back on.");

        Paragraph("A radio may not show exactly 100 watts on every band. This is due to non-linearities in the " +
              "power amplifier, and it is not a radio defect. RF power levels are within 10% of the rated value " +
              "either way (90 to 110 watts on a 100 W radio). They also depend on the supply voltage.");

        Heading("Power alarms");
        Paragraph("Elenchus learns what is normal from the first three transmit cycles with the same settings, " +
              "then raises a red alarm, and marks the graph, if two cycles in a row show forward power down, " +
              "or reflected power up (compared with forward), by your limit. Both start at 15%. Change them " +
              "with Help, then Power alarm limits.");
        Paragraph("Changing power, antenna, mode, frequency or the tuner starts afresh, as does changing the " +
              "transmit audio level. Forward power is only judged on steady signals (CW, digital modes, FM and " +
              "TUNE), because voice power follows your voice.");

        Heading("Notes and copying");
        Item("Add a note", "Type in the Note box and press Enter.");
        Item("Attach it", "Click an entry first (\"I pressed TUNE here\"). The note is listed under it.");
        Item("Copy", "Select entries with Shift or Ctrl click, then press Ctrl+C or right-click.");

        Heading("New and unknown codes");
        Paragraph("When the radio sends something Elenchus does not know, or you add an alarm of your own, " +
              "the Report new codes button shows a count. Pressing it shows exactly what would be shared. " +
              "You can edit it, and nothing is sent until you submit it on GitHub.");
        Paragraph("Add your own alarms to dictionary.user.json, in the same folder as the program. " +
              "Updates never replace that file. Restart or reconnect to use a new entry.");

        Heading("No meter data? (readings show n/a)");
        Paragraph("Press Fix firewall, approve the Windows prompt, then disconnect and connect again. " +
              "Your network must be set to Private in Windows.");

        Heading("Keeping logs under control");
        Paragraph("Elenchus offers to tidy up when the logs pass 500 MB, or once a month when some are over " +
              "30 days old. You can zip old logs into the archive folder or delete them. Nothing happens " +
              "without your say-so. Help, then Clean up logs, does it any time.");

        Heading("Before you share logs");
        Paragraph("Logs can contain your IP addresses, radio serial number, callsign and location. " +
              "Check them before posting them publicly.");

        Heading("More");
        Paragraph(Updater.ProjectPage);
    }

    int Pixels(int at96Dpi) => at96Dpi * DeviceDpi / 96;

    void Add(string text, Font font, Color colour)
    {
        _page.SelectionStart = _page.TextLength;
        _page.SelectionFont = font;
        _page.SelectionColor = colour;
        _page.AppendText(text);
    }

    void Margins(int indent, int hanging, params int[] tabs)
    {
        _page.SelectionStart = _page.TextLength;
        _page.SelectionIndent = Pixels(indent);
        _page.SelectionHangingIndent = Pixels(hanging);
        _page.SelectionRightIndent = Pixels(16);
        _page.SelectionTabs = tabs.Select(Pixels).ToArray();
    }

    void Line(string text, Font font, Color colour)
    {
        Margins(0, 0);
        Add(text + "\n", font, colour);
    }

    void Heading(string text)
    {
        Line("", _body, Color.Black);
        Line(text, _heading, Palette.Blue);
        Line("", _small, Color.Black);
    }

    void Paragraph(string text)
    {
        Line(text, _body, Color.Black);
        Line("", _small, Color.Black);
    }

    /// A name in bold with its explanation in a column beside it.
    void Item(string name, string explanation)
    {
        Margins(8, 150, 158);
        Add(name + "\t", _bold, Palette.Navy);
        Add(explanation + "\n", _body, Color.Black);
    }
}
