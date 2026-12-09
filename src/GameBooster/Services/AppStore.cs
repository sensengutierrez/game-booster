using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameBooster.Services;

/// <summary>One app in the "Iba pang apps namin" list. The list lives in store/apps.json in the repo.</summary>
public sealed class StoreApp : INotifyPropertyChanged
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("self")] public bool IsSelf { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("platform")] public string Platform { get; set; } = "";
    [JsonPropertyName("image")] public string? Image { get; set; }
    /// <summary>owner/repo whose latest Release holds the download.</summary>
    [JsonPropertyName("release")] public string? Release { get; set; }
    /// <summary>End of the Release asset's file name, e.g. "-win-x64.zip" or ".apk".</summary>
    [JsonPropertyName("asset")] public string? Asset { get; set; }
    /// <summary>Direct download link, used when there is no Release.</summary>
    [JsonPropertyName("download")] public string? Download { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "available";

    private string _button = "Download";
    private bool _canClick = true;
    private string _note = "";

    [JsonIgnore] public string? LocalPath { get; set; }
    [JsonIgnore] public string ButtonText { get => _button; set { _button = value; Changed(); } }
    [JsonIgnore] public bool CanClick { get => _canClick; set { _canClick = value; Changed(); } }
    [JsonIgnore] public string Note { get => _note; set { _note = value; Changed(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}

public static class AppStore
{
    public const string ManifestUrl = "https://raw.githubusercontent.com/sensengutierrez/game-booster/main/store/apps.json";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GameBooster-Store/1.0");
        return c;
    }

    public static string DownloadDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "GameBooster Apps");

    public static async Task<List<StoreApp>> LoadAsync()
    {
        var json = await Http.GetStringAsync(ManifestUrl + "?t=" + DateTime.UtcNow.Ticks);
        return JsonSerializer.Deserialize<List<StoreApp>>(json) ?? new();
    }

    /// <summary>
    /// Finds the file to download: the newest published Release that has a matching asset
    /// (a repo can publish several apps, each under its own tags), or the direct link.
    /// "asset" is an exact file name, or an ending like ".apk" when it starts with "." or "-".
    /// </summary>
    public static async Task<(string url, string fileName, string tag)?> ResolveAsync(StoreApp app)
    {
        if (!string.IsNullOrEmpty(app.Release))
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{app.Release}/releases?per_page=30");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var exact = app.Asset is { Length: > 0 } a0 && a0[0] != '.' && a0[0] != '-';
            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (rel.GetProperty("draft").GetBoolean() || rel.GetProperty("prerelease").GetBoolean()) continue;
                foreach (var a in rel.GetProperty("assets").EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    var match = app.Asset is null
                                || (exact ? name.Equals(app.Asset, StringComparison.OrdinalIgnoreCase)
                                          : name.EndsWith(app.Asset, StringComparison.OrdinalIgnoreCase));
                    if (match)
                        return (a.GetProperty("browser_download_url").GetString()!, name, rel.GetProperty("tag_name").GetString() ?? "");
                }
            }
            return null;
        }
        if (!string.IsNullOrEmpty(app.Download))
            return (app.Download!, Path.GetFileName(new Uri(app.Download!).LocalPath), "");
        return null;
    }

    /// <summary>Downloads into Downloads\GameBooster Apps. Zips are extracted. Returns what to open.</summary>
    public static async Task<string> DownloadAsync(string url, string fileName, IProgress<double> progress)
    {
        Directory.CreateDirectory(DownloadDir);
        var dest = Path.Combine(DownloadDir, fileName);
        using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? -1;
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var f = File.Create(dest);
            var buf = new byte[81920];
            long read = 0;
            int n;
            while ((n = await src.ReadAsync(buf)) > 0)
            {
                await f.WriteAsync(buf.AsMemory(0, n));
                read += n;
                if (total > 0) progress.Report((double)read / total);
            }
        }

        if (!dest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return dest;
        var folder = Path.Combine(DownloadDir, Path.GetFileNameWithoutExtension(fileName));
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        ZipFile.ExtractToDirectory(dest, folder);
        File.Delete(dest);
        return folder;
    }
}
