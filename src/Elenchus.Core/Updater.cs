using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Elenchus;

public record Release(Version Version, string Page, string? ZipUrl, string? Sha256);

/// Fetches the newest published release from GitHub and installs it over this copy.
/// Nothing is contacted until the user asks.
public static class Updater
{
    public const string ProjectPage = "https://github.com/va3mw/Elenchus";
    public const string ReleasesPage = "https://github.com/va3mw/Elenchus/releases/latest";
    const string Api = "https://api.github.com/repos/va3mw/Elenchus/releases/latest";
    const string Downloads = "https://github.com/va3mw/Elenchus/releases/download/";
    const string Exe = "Elenchus.exe", Dictionary = "dictionary.json";

    static HttpClient Client()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Elenchus", AppInfo.Version));
        return client;
    }

    public static async Task<Release> LatestAsync()
    {
        using var client = Client();
        return Parse(await client.GetStringAsync(Api));
    }

    public static Release Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var version = Version.Parse(root.GetProperty("tag_name").GetString()!.TrimStart('v'));
        string page = root.GetProperty("html_url").GetString()!;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != $"Elenchus-{version}-win-x64.zip") continue;
            string url = asset.GetProperty("browser_download_url").GetString()!;
            string? digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            if (!url.StartsWith(Downloads) || digest?.StartsWith("sha256:") != true) break;
            return new Release(version, page, url, digest[7..]);
        }
        return new Release(version, page, null, null);   // the program is not attached (yet)
    }

    /// Downloads the release and refuses it unless it matches the checksum GitHub published.
    public static async Task<string> DownloadAsync(Release release, IProgress<int>? percent = null)
    {
        string zip = Path.Combine(Path.GetTempPath(), $"Elenchus-{release.Version}-{Guid.NewGuid():N}.zip");
        try
        {
            using var client = Client();
            using var response = await client.GetAsync(release.ZipUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0, done = 0;
            using (var from = await response.Content.ReadAsStreamAsync())
            using (var to = File.Create(zip))
            {
                var buffer = new byte[81920];
                for (int read; (read = await from.ReadAsync(buffer)) > 0;)
                {
                    await to.WriteAsync(buffer.AsMemory(0, read));
                    done += read;
                    if (total > 0) percent?.Report((int)(done * 100 / total));
                }
            }
            Verify(zip, release.Sha256!);
            return zip;
        }
        catch
        {
            File.Delete(zip);
            throw;
        }
    }

    public static void Verify(string file, string sha256)
    {
        string actual;
        using (var stream = File.OpenRead(file)) actual = Convert.ToHexString(SHA256.HashData(stream));
        if (actual.Equals(sha256, StringComparison.OrdinalIgnoreCase)) return;
        File.Delete(file);
        throw new InvalidDataException("The download does not match the published checksum, so it was not installed.");
    }

    /// Replaces the program in its own folder. Windows allows a running .exe to be renamed,
    /// but not overwritten, so the old one is set aside and removed at the next start.
    public static void Install(string zip, string programPath)
    {
        string folder = Path.GetDirectoryName(programPath)!;
        string fresh = programPath + ".new", old = programPath + ".old";
        using var archive = ZipFile.OpenRead(zip);
        var exe = archive.GetEntry(Exe) ?? throw new InvalidDataException($"The download does not contain {Exe}.");
        exe.ExtractToFile(fresh, overwrite: true);
        File.Move(programPath, old, overwrite: true);
        try { File.Move(fresh, programPath); }
        catch { File.Move(old, programPath); throw; }

        // The user may have edited the dictionary, so move their additions to their own file
        // and keep a copy of the whole thing.
        KnownCodes.KeepAdditions(folder);
        if (archive.GetEntry(Dictionary) is not { } entry) return;
        string current = Path.Combine(folder, Dictionary), incoming = current + ".new";
        entry.ExtractToFile(incoming, overwrite: true);
        if (File.Exists(current) && !File.ReadAllBytes(current).AsSpan().SequenceEqual(File.ReadAllBytes(incoming)))
            File.Copy(current, Path.Combine(folder, "dictionary.previous.json"), overwrite: true);
        File.Move(incoming, current, overwrite: true);
    }

    /// Removes the program set aside by the last update. Fails quietly if it is still closing.
    public static void CleanUp(string programPath)
    {
        try { File.Delete(programPath + ".old"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
