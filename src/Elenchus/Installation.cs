using System.Diagnostics;
using Microsoft.Win32;

namespace Elenchus.App;

/// Installing for the current user: the program files, a desktop shortcut, a "VA3MW Tools"
/// folder in the Start menu and an entry in Windows' list of installed apps.
static class Installation
{
    const string Title = "Elenchus setup";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Elenchus";

    static string DesktopLink => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Elenchus.lnk");
    static string Programs => Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    static string MenuFolder => Path.Combine(Programs, "VA3MW Tools");
    // Up to 0.21.0 the shortcuts were in this folder.
    static string OldMenuFolder => Path.Combine(Programs, "Flex Radio");
    static string MenuLink => Path.Combine(MenuFolder, "Elenchus.lnk");
    // A second entry also stops Windows 11 from hiding a folder that holds only one.
    static string RemoveLink => Path.Combine(MenuFolder, "Uninstall Elenchus.lnk");

    public static bool IsInstalled => File.Exists(Installer.Program);

    static bool RunningInstalled => Installer.SamePath(Environment.ProcessPath!, Installer.Program);

    /// Returns true if this copy should now close, because the installed one was started.
    public static bool Install(IWin32Window owner)
    {
        // A developer build is many files, and copying only the .exe would not work.
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "Elenchus.dll")))
        {
            Tell(owner, "This is a developer build. Use build.cmd, or a release download, and install that.");
            return false;
        }

        var current = Version.Parse(AppInfo.Version);
        var installed = Installer.InstalledVersion(Installer.Program);
        string warning = installed > current
            ? $"Version {installed} is already installed. This would replace it with the older {current}.\n\n" : "";
        if (!Ask(owner, warning +
                $"Install Elenchus {current} on this computer, for your Windows account?\n\n" +
                $"Program: {Installer.Folder}\n" +
                "Shortcuts: on the desktop, and under VA3MW Tools in the Start menu"))
            return false;

        try
        {
            Installer.Copy(Environment.ProcessPath!, Installer.Folder);
            Shortcut(DesktopLink, "", "FlexRadio diagnostics");
            MenuShortcuts();
            Register(current);
        }
        catch (Exception e)
        {
            Tell(owner, $"The installation did not finish: {e.Message}");
            return false;
        }

        if (RunningInstalled)
        {
            Tell(owner, "The shortcuts have been put in place.");
            return false;
        }
        if (!Ask(owner, "Elenchus is installed.\n\n" +
                "The Windows Firewall rule belongs to a program's location, so press Fix firewall once in " +
                "the installed copy if meter data is missing.\n\nStart the installed copy now?"))
            return false;
        Process.Start(new ProcessStartInfo(Installer.Program) { UseShellExecute = true });
        return true;
    }

    /// Returns true if this copy should now close, because it is the one being removed.
    public static bool Remove(IWin32Window? owner)
    {
        if (!Ask(owner, "Remove Elenchus from this computer?\n\n" +
                "The program and its shortcuts are deleted. Your logs, settings, own alarms " +
                "(dictionary.user.json) and any firewall rule are kept."))
            return false;

        if (OtherCopyRunning())
        {
            Tell(owner, "Close the other Elenchus window first, then try again.");
            return false;
        }

        try
        {
            File.Delete(DesktopLink);
            RemoveMenuLinks(MenuFolder);
            RemoveMenuLinks(OldMenuFolder);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);

            // A running program cannot delete itself, so PowerShell finishes after it closes.
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add(Installer.RemoveScript(Installer.Folder, RunningInstalled ? Environment.ProcessId : null));
            using var process = Process.Start(start);
        }
        catch (Exception e)
        {
            Tell(owner, $"Elenchus could not be removed completely: {e.Message}");
            return false;
        }

        Tell(owner, "Elenchus has been removed.");
        return RunningInstalled;
    }

    static void MenuShortcuts()
    {
        Directory.CreateDirectory(MenuFolder);
        Shortcut(MenuLink, "", "FlexRadio diagnostics");
        Shortcut(RemoveLink, "--uninstall", "Remove Elenchus from this computer");
        RemoveMenuLinks(OldMenuFolder);
    }

    /// Deletes our shortcuts in the folder, and the folder if nothing else is in it.
    static void RemoveMenuLinks(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string link in new[] { MenuLink, RemoveLink }) File.Delete(Path.Combine(folder, Path.GetFileName(link)));
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }

    /// Keeps the version in Windows' app list right after an update, and moves the Start menu
    /// shortcuts of an older version.
    public static void Refresh()
    {
        try
        {
            if (!RunningInstalled) return;
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey, writable: true);
            key?.SetValue("DisplayVersion", AppInfo.Version);
            if (File.Exists(Path.Combine(OldMenuFolder, Path.GetFileName(MenuLink)))) MenuShortcuts();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or System.Runtime.InteropServices.COMException) { }
    }

    static void Register(Version version)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Elenchus");
        key.SetValue("DisplayVersion", version.ToString());
        key.SetValue("Publisher", "VA3MW");
        key.SetValue("DisplayIcon", Installer.Program);
        key.SetValue("InstallLocation", Installer.Folder);
        key.SetValue("UninstallString", $"\"{Installer.Program}\" --uninstall");
        key.SetValue("URLInfoAbout", Updater.ProjectPage);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    static void Shortcut(string path, string arguments, string description)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = Installer.Program;
        link.Arguments = arguments;
        link.WorkingDirectory = Installer.Folder;
        link.Description = description;
        link.Save();
    }

    static bool OtherCopyRunning()
    {
        foreach (var process in Process.GetProcessesByName("Elenchus"))
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;
                try
                {
                    if (process.MainModule?.FileName is { } path && Installer.SamePath(path, Installer.Program)) return true;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        return false;
    }

    static bool Ask(IWin32Window? owner, string question) =>
        MessageBox.Show(owner, question, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    static void Tell(IWin32Window? owner, string message) => MessageBox.Show(owner, message, Title);
}
