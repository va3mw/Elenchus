using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Elenchus;

/// The log folder of one connection.
public record SessionLog(string Folder, DateTime LastUsed, long Bytes);

/// Zips or deletes old session logs. Only folders that Elenchus itself named are touched, and
/// the archive folder is never deleted from.
public static class LogCleanup
{
    public const long Large = 500L * 1024 * 1024;
    public const int KeepDays = 30;
    public const string ArchiveName = "archive";

    public static List<SessionLog> Sessions(string root)
    {
        if (!Directory.Exists(root)) return new();
        var found = new List<SessionLog>();
        foreach (var folder in new DirectoryInfo(root).GetDirectories())
        {
            if (!Regex.IsMatch(folder.Name, @"^\d{8}-\d{6}$")) continue;
            var files = folder.GetFiles();
            // Age is when it was last written, so a long-running connection is not "old".
            var used = files.Length == 0 ? folder.LastWriteTime : files.Max(f => f.LastWriteTime);
            found.Add(new SessionLog(folder.FullName, used, files.Sum(f => f.Length)));
        }
        return found;
    }

    /// Everything in the log folder, archives included.
    public static long TotalBytes(string root) => Directory.Exists(root)
        ? new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;

    public static List<SessionLog> Older(IEnumerable<SessionLog> sessions, int days, string? keep = null) =>
        sessions.Where(s => s.LastUsed < DateTime.Now.AddDays(-days) && s.Folder != keep).ToList();

    /// Moves a session into archive\year-month\name.zip. The originals are deleted only after
    /// the zip has been read back and holds every file.
    public static void Zip(SessionLog session, string root)
    {
        CheckNotInUse(session);
        var files = new DirectoryInfo(session.Folder).GetFiles();
        string month = session.LastUsed.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        string folder = Path.Combine(root, ArchiveName, month);
        Directory.CreateDirectory(folder);

        string name = Path.GetFileName(session.Folder);
        string target = Path.Combine(folder, name + ".zip");
        for (int copy = 2; File.Exists(target); copy++) target = Path.Combine(folder, $"{name}-{copy}.zip");

        string partial = target + ".tmp";
        try
        {
            File.Delete(partial);
            using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
                foreach (var file in files) zip.CreateEntryFromFile(file.FullName, file.Name, CompressionLevel.Optimal);
            using (var zip = ZipFile.OpenRead(partial))
                if (files.Any(f => zip.GetEntry(f.Name)?.Length != f.Length))
                    throw new IOException("The zip file did not check out.");
            File.Move(partial, target);
        }
        finally { File.Delete(partial); }
        Delete(session);
    }

    public static void Delete(SessionLog session)
    {
        CheckNotInUse(session);
        foreach (var file in Directory.GetFiles(session.Folder)) File.Delete(file);
        Directory.Delete(session.Folder);
    }

    /// Fails before anything is removed if another copy of Elenchus is still writing here.
    static void CheckNotInUse(SessionLog session)
    {
        foreach (var file in Directory.GetFiles(session.Folder))
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) { }
    }

    public static string Size(long bytes) => bytes >= 1L << 30
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 30):0.0} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 20):0.#} MB");
}
