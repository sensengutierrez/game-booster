using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace GameBooster.Services;

public sealed record UpdateInfo(Version Version, string Tag, string DownloadUrl, string PageUrl, string Notes, string? SetupUrl = null);

/// <summary>
/// Checks the public GitHub repo's latest Release and swaps the .exe in place.
/// Windows lets a running .exe be renamed, so: running -> .old, new -> running name, restart.
/// </summary>
public static class Updater
{
    public const string Repo = "sensengutierrez/game-booster";
    public static string RepoUrl => $"https://github.com/{Repo}";

    public static Version Current => Normalize(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0));

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GameBooster-Updater/1.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static Version? ParseTag(string tag) =>
        Version.TryParse(tag.Trim().TrimStart('v', 'V'), out var v) ? Normalize(v) : null;

    /// <summary>Returns the newer release, or null when up to date or the repo can't be reached.</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        using var resp = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var version = ParseTag(tag);
        if (version is null || version <= Current) return null;

        string? url = null, setup = null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                url = asset.GetProperty("browser_download_url").GetString();
            else if (name.StartsWith("GameBooster-Setup-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                setup = asset.GetProperty("browser_download_url").GetString();
        }
        if (url is null) return null;

        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? RepoUrl : RepoUrl;
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        return new UpdateInfo(version, tag, url, page, notes, setup);
    }

    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{A79566DF-84B2-4BDA-992E-E0CA39F7EEB4}_is1";

    /// <summary>True when this copy was installed by Setup (Program Files or the older per-user Setup).</summary>
    public static bool InstalledBySetup
    {
        get
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
            if (string.IsNullOrEmpty(dir)) return false;
            foreach (var hive in new[] { Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryHive.CurrentUser })
            {
                try
                {
                    using var b = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, Microsoft.Win32.RegistryView.Registry64);
                    using var k = b.OpenSubKey(UninstallKey);
                    if (k?.GetValue("InstallLocation") is string loc && string.Equals(loc.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { }
            }
            return false;
        }
    }

    /// <summary>Downloads the newest Setup to %TEMP% and returns its path.</summary>
    public static async Task<string> DownloadSetupAsync(UpdateInfo info)
    {
        var dir = Path.Combine(Path.GetTempPath(), "GameBoosterUpdate");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"GameBooster-Setup-{info.Tag}.exe");
        await using (var s = await Http.GetStreamAsync(info.SetupUrl!))
        await using (var f = File.Create(file))
            await s.CopyToAsync(f);
        return file;
    }

    /// <summary>Downloads the zip and returns the path of the new GameBooster.exe in %TEMP%.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info)
    {
        var dir = Path.Combine(Path.GetTempPath(), "GameBoosterUpdate");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, "update.zip");
        await using (var s = await Http.GetStreamAsync(info.DownloadUrl))
        await using (var f = File.Create(zip))
            await s.CopyToAsync(f);

        using var archive = ZipFile.OpenRead(zip);
        var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals("GameBooster.exe", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException(Core.L.P("Walang GameBooster.exe sa update.", "No GameBooster.exe in the update."));
        var exe = Path.Combine(dir, "GameBooster.exe");
        entry.ExtractToFile(exe, overwrite: true);
        return exe;
    }

    /// <summary>Puts the new exe in place of the running one. Returns the path to start.</summary>
    public static string Install(string newExe)
    {
        var current = Environment.ProcessPath ?? throw new InvalidOperationException(Core.L.P("Hindi makita ang app path.", "Can't find the app path."));
        var old = current + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(current, old);
        try
        {
            File.Move(newExe, current);
        }
        catch
        {
            File.Move(old, current); // put the working version back
            throw;
        }
        return current;
    }

    /// <summary>Called at start: writes this exe's version into the Setup uninstall entry, if there is one.</summary>
    public static void SyncInstalledVersion()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{A79566DF-84B2-4BDA-992E-E0CA39F7EEB4}_is1", writable: true);
            if (k is null) return;
            var v = Current.ToString(3);
            if (k.GetValue("DisplayVersion") as string != v) k.SetValue("DisplayVersion", v);
            if (k.GetValue("DisplayName") as string is { } n && n.StartsWith("Game Booster ") && n != "Game Booster") k.SetValue("DisplayName", "Game Booster");
        }
        catch { }
    }

    /// <summary>Deletes the previous version left by the last update.</summary>
    public static void CleanupOld()
    {
        try
        {
            var old = Environment.ProcessPath + ".old";
            if (File.Exists(old)) File.Delete(old);
        }
        catch
        {
            // Still locked for a moment after the restart; next launch deletes it.
        }
    }
}
