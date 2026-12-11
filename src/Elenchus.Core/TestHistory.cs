using System.Globalization;

namespace Elenchus;

/// Power test reports, kept together so any of them can be read again. They sit inside the log
/// folder, where log clean-up leaves them alone.
public static class TestHistory
{
    public static string Folder(string logRoot) => Path.Combine(logRoot, "power-tests");

    /// One file per test run, named by when it started and the radio's serial number.
    public static string FileFor(string logRoot, DateTime started, string serial, bool practice)
    {
        string safe = new(serial.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
        string name = string.Create(CultureInfo.InvariantCulture,
            $"{started:yyyy-MM-dd_HH-mm-ss}_{(safe == "" ? "unknown-serial" : safe)}{(practice ? "_practice" : "")}.txt");
        return Path.Combine(Folder(logRoot), name);
    }

    public static void Save(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text.ReplaceLineEndings("\r\n"));
    }

    /// Newest first. The names start with the date, so they sort by themselves.
    public static List<string> All(string logRoot) => Directory.Exists(Folder(logRoot))
        ? Directory.GetFiles(Folder(logRoot), "*.txt").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToList()
        : new();
}
