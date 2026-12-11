using System.Diagnostics;

namespace Elenchus;

/// The files of an installed copy. Shortcuts and the Windows app list are handled by the
/// screen, because they exist only on Windows.
public static class Installer
{
    public const string Exe = "Elenchus.exe";

    /// Per user, so that no administrator rights are needed and updates can write to it.
    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Elenchus");

    public static string Program => Path.Combine(Folder, Exe);

    public static Version? InstalledVersion(string program)
    {
        if (!File.Exists(program)) return null;
        var info = FileVersionInfo.GetVersionInfo(program);
        return new Version(info.FileMajorPart, info.FileMinorPart, Math.Max(0, info.FileBuildPart));
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// Copies the program and its dictionaries into the folder. The user's own dictionary is
    /// never replaced.
    public static void Copy(string sourceProgram, string folder)
    {
        string source = Path.GetDirectoryName(Path.GetFullPath(sourceProgram))!;
        string program = Path.Combine(folder, Exe);
        if (SamePath(sourceProgram, program)) return;
        Directory.CreateDirectory(folder);

        // A copy that is running cannot be overwritten, but it can be renamed.
        if (File.Exists(program)) File.Move(program, program + ".old", overwrite: true);
        File.Copy(sourceProgram, program);

        string shipped = Path.Combine(source, KnownCodes.Shipped);
        if (File.Exists(shipped))
        {
            KnownCodes.KeepAdditions(folder);
            File.Copy(shipped, Path.Combine(folder, KnownCodes.Shipped), overwrite: true);
        }
        string mine = Path.Combine(source, KnownCodes.Users), theirs = Path.Combine(folder, KnownCodes.Users);
        if (File.Exists(mine) && !File.Exists(theirs)) File.Copy(mine, theirs);
    }

    /// PowerShell that deletes the installed files, after the given process has ended. It
    /// leaves dictionary.user.json, and the folder too unless it ends up empty.
    public static string RemoveScript(string folder, int? waitFor)
    {
        var files = new[] { Exe, Exe + ".old", Exe + ".new", KnownCodes.Shipped, KnownCodes.Shipped + ".new", KnownCodes.Previous }
            .Select(name => Firewall.Quoted(Path.Combine(folder, name)));
        string wait = waitFor is { } id ? $"Wait-Process -Id {id} -Timeout 60; " : "";
        return "$ErrorActionPreference = 'SilentlyContinue'; " + wait +
            $"foreach ($file in {string.Join(", ", files)}) {{ Remove-Item -LiteralPath $file -Force }}; " +
            $"if (-not (Get-ChildItem -LiteralPath {Firewall.Quoted(folder)} -Force)) {{ Remove-Item -LiteralPath {Firewall.Quoted(folder)} -Force }}";
    }
}
