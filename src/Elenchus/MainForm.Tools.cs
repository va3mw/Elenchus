using System.Diagnostics;

namespace Elenchus.App;

/// The top bar (power test, log folder, update, firewall, report, help menu) and the pop-out windows.
sealed partial class MainForm
{
    ToolStrip BuildTopBar()
    {
        var bar = new ToolStrip
        {
            Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 2, 8, 2),
            BackColor = Color.White
        };
        bar.Items.AddRange(new ToolStripItem[] { _powerTest, _pastTests, new ToolStripSeparator(), _logs, new ToolStripSeparator(), _update, new ToolStripSeparator(),
            _firewall, new ToolStripSeparator(), _report,
            new ToolStripSeparator(), _help });
        _logs.Click += (_, _) => OpenLogs();
        _update.Click += async (_, _) => await UpdateAsync();
        _firewall.Click += async (_, _) => await FixFirewallAsync();
        _report.Click += (_, _) => ShowReport();
        _powerTest.Click += (_, _) => ShowPowerTest();
        _pastTests.Click += (_, _) =>
        {
            using var form = new PastTestsForm(_logRoot) { Icon = Icon };
            form.ShowDialog(this);
        };
        BuildHelpMenu();
        CountFindings();
        return bar;
    }

    void BuildHelpMenu()
    {
        var guide = new ToolStripMenuItem("User guide", null, (_, _) => ShowHelp()) { ShortcutKeyDisplayString = "F1" };
        var install = new ToolStripMenuItem("Install on this computer...", null,
            (_, _) => { if (Installation.Install(this)) Close(); });
        var remove = new ToolStripMenuItem("Remove from this computer...", null,
            (_, _) => { if (Installation.Remove(this)) Close(); });
        var limits = new ToolStripMenuItem("Power alarm limits...", null, (_, _) => ShowAlarmLimits());
        var cleanUp = new ToolStripMenuItem("Clean up logs...", null, (_, _) => ShowLogCleanup());
        var about = new ToolStripMenuItem("About", null, (_, _) => ShowAbout());
        var celsius = new ToolStripMenuItem("Celsius (\u00B0C)", null, (_, _) => SetFahrenheit(false));
        var fahrenheit = new ToolStripMenuItem("Fahrenheit (\u00B0F)", null, (_, _) => SetFahrenheit(true));
        var units = new ToolStripMenuItem("Temperature units");
        units.DropDownItems.AddRange(new ToolStripItem[] { celsius, fahrenheit });
        units.DropDownOpening += (_, _) =>
        {
            celsius.Checked = !Temperature.Fahrenheit;
            fahrenheit.Checked = Temperature.Fahrenheit;
        };
        _help.DropDownItems.AddRange(new ToolStripItem[] { guide, new ToolStripSeparator(), units, limits, cleanUp, install, remove,
            new ToolStripSeparator(), about });
        _help.DropDownOpening += (_, _) => remove.Enabled = Installation.IsInstalled;
    }

    /// At start, offers to tidy the logs: weekly while they are large, otherwise monthly once
    /// there is something older than 30 days.
    async Task RemindAboutLogsAsync()
    {
        try
        {
            var (total, old) = await Task.Run(() => (LogCleanup.TotalBytes(_logRoot),
                LogCleanup.Older(LogCleanup.Sessions(_logRoot), LogCleanup.KeepDays).Count));
            if (IsDisposed) return;
            double days = (DateTime.Now - _settings.LastLogReminder).TotalDays;
            if (!(total >= LogCleanup.Large && days >= 7) && !(old > 0 && days >= 30)) return;
            _settings.LastLogReminder = DateTime.Now;
            _settings.Save();
            ShowLogCleanup();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _status.Text = $"Could not check the log folder: {e.Message}";
        }
    }

    void ShowLogCleanup()
    {
        try
        {
            using var form = new LogCleanupForm(_logRoot, _session?.LogDirectory) { Icon = Icon };
            form.ShowDialog(this);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not read the log folder: {e.Message}", "Clean up logs");
        }
    }

    void ShowPowerTest()
    {
        if (_session == null)
        {
            MessageBox.Show(this, "Connect to the radio first, with SmartSDR or Maestro running.", "Power test");
            return;
        }
        using var form = new PowerTestForm(_session) { Icon = Icon };
        form.ShowDialog(this);
    }

    void ShowAlarmLimits()
    {
        using var form = new AlarmLimitsForm { Icon = Icon };
        if (form.ShowDialog(this) != DialogResult.OK) return;
        AlarmLimits.PowerDropPercent = _settings.PowerDropPercent = form.PowerDropPercent;
        AlarmLimits.ReflectedRisePercent = _settings.ReflectedRisePercent = form.ReflectedRisePercent;
        _settings.Save();
    }

    void SetFahrenheit(bool fahrenheit)
    {
        Temperature.Fahrenheit = _settings.Fahrenheit = fahrenheit;
        _settings.Save();
        // Redraw what is on screen, which may be from a connection that has since closed.
        _meters.Items.Clear();
        if (_graphSource != null)
        {
            var readings = Readings(_graphSource);
            ShowMeters(readings);
            if (_session != null) ShowTiles(readings, _session.Monitor.TxState);
        }
        if (_graphForm is { IsDisposed: false }) _graphForm.ShowHistory(_graphSource?.History() ?? [], _graphSource?.Faults() ?? []);
    }

    /// Shows on the button how many codes are waiting to be reported.
    void CountFindings()
    {
        int count = _findings.Items().Count + _additions.Count;
        string text = count == 0 ? "Report new codes" : $"Report new codes ({count})";
        if (_report.Text != text) _report.Text = text;
    }

    void ShowReport()
    {
        // Read the files again, so that an alarm added a moment ago is included.
        _additions = KnownCodes.Load().Additions;
        CountFindings();
        var found = _findings.Items();
        if (found.Count == 0 && _additions.Count == 0)
        {
            MessageBox.Show(this,
                "There is nothing new to report. The radio has sent nothing unknown since Elenchus started, " +
                "and no alarms have been added to the dictionary files.", "Report new codes");
            return;
        }
        using var form = new ReportForm(Report.Title(found, _additions),
            Report.Body(AppInfo.Version, _findings.Radios(), found, _additions)) { Icon = Icon };
        form.ShowDialog(this);
    }

    void ShowAbout() => MessageBox.Show(this,
        $"Elenchus {AppInfo.Version}\nFlexRadio diagnostics\n\n" +
        "Author: Michael Walker, VA3MW (and Claude)\n\n" +
        "An independent amateur radio project, not an official FlexRadio product.\n\n" +
        Updater.ProjectPage,
        "About Elenchus");

    async Task UpdateAsync()
    {
        _update.Enabled = false;
        var label = _update.Text;
        bool restarting = false;
        try
        {
            _update.Text = "Checking...";
            var release = await Updater.LatestAsync();
            if (release.Version <= Version.Parse(AppInfo.Version))
            {
                Tell($"You are up to date (version {AppInfo.Version}).");
                return;
            }
            if (release.ZipUrl == null)
            {
                Tell($"Version {release.Version} has been released, but its download is not ready. Try again in a few minutes.");
                return;
            }
            var answer = MessageBox.Show(this,
                $"Version {release.Version} is available. You have {AppInfo.Version}.\n\n" +
                "Download and install it now? Elenchus will restart, and any connection will be closed.",
                "Elenchus update", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            string program = Environment.ProcessPath!;
            var progress = new Progress<int>(p => { if (!restarting) _update.Text = $"Downloading {p}%"; });
            string zip = await Updater.DownloadAsync(release, progress);
            if (IsDisposed) { File.Delete(zip); return; }   // closed while downloading
            restarting = true;
            _update.Text = "Installing...";
            if (_session != null) await DisconnectAsync();
            Updater.Install(zip, program);
            File.Delete(zip);
            Process.Start(new ProcessStartInfo(program) { UseShellExecute = true });
            Close();
        }
        catch (Exception e)
        {
            restarting = false;
            Tell($"The update did not work: {e.Message}\n\nYou can download it yourself from\n{Updater.ReleasesPage}");
        }
        finally
        {
            if (!IsDisposed) { _update.Text = label; _update.Enabled = true; }
        }

        void Tell(string message) { if (!IsDisposed) MessageBox.Show(this, message, "Elenchus update"); }
    }

    async Task FixFirewallAsync()
    {
        string program = Environment.ProcessPath!;
        var answer = MessageBox.Show(this,
            "This adds a Windows Firewall rule so the radio's meter data can reach Elenchus:\n\n" +
            "Allow incoming UDP, on private and domain networks, for\n" + program + "\n\n" +
            "Any existing incoming rules for this program are replaced. Windows will ask for " +
            "administrator permission. Continue?",
            "Elenchus firewall rule", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        _firewall.Enabled = false;
        try
        {
            // The full path, so that nothing else named powershell.exe can be run as administrator.
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add(Firewall.Script(program));
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();

            Tell(process.ExitCode switch
            {
                0 => "The firewall rule is in place. If meter data is still missing, disconnect and connect again.",
                Firewall.NoPrivateNetwork => "The rule was added, but Windows has your network set to Public, where it does not apply.\n\n" +
                    "In Windows Settings, open Network & internet and set your network to Private.",
                _ => "Windows would not add the rule. See the firewall section of the README to add it by hand."
            });
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Tell($"No rule was added: {e.Message}");   // for example, the permission prompt was declined
        }
        finally { if (!IsDisposed) _firewall.Enabled = true; }

        void Tell(string message) { if (!IsDisposed) MessageBox.Show(this, message, "Elenchus firewall rule"); }
    }

    void ShowHelp()
    {
        if (_helpForm == null || _helpForm.IsDisposed) _helpForm = new HelpForm { Icon = Icon };
        _helpForm.Show();
        if (_helpForm.WindowState == FormWindowState.Minimized) _helpForm.WindowState = FormWindowState.Normal;
        _helpForm.Activate();
    }

    void ShowGraphs()
    {
        if (_graphForm == null || _graphForm.IsDisposed) _graphForm = new GraphForm { Icon = Icon };
        _graphForm.Show();
        if (_graphForm.WindowState == FormWindowState.Minimized) _graphForm.WindowState = FormWindowState.Normal;
        _graphForm.Activate();
        _graphForm.ShowHistory(_graphSource?.History() ?? [], _graphSource?.Faults() ?? []);
    }
}
