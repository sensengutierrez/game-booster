using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameBooster.Core;

namespace GameBooster.Services;

/// <summary>
/// The recorder's engine is ffmpeg (free, open source, GPL). It isn't inside the installer, to keep it small:
/// the first time you record, Game Booster downloads it once from the FFmpeg-Builds project and checks its SHA-256.
/// </summary>
public static class FfmpegTool
{
    public static string Dir => Path.Combine(App.DataDir, "ffmpeg");
    public static string ExePath => Path.Combine(Dir, "ffmpeg.exe");
    public static bool IsReady => File.Exists(ExePath);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GameBooster-Recorder/1.0");
        return c;
    }

    /// <summary>Where the engine comes from: the public FFmpeg-Builds project (newest stable release build, GPL).</summary>
    public const string SourceRepo = "BtbN/FFmpeg-Builds";

    /// <summary>Downloads ffmpeg if it isn't here yet, checks it against the project's own SHA-256 list. progress gets 0..1.</summary>
    public static async Task EnsureAsync(IProgress<double>? progress, CancellationToken ct)
    {
        if (IsReady) return;
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{SourceRepo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await Http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        string? name = null, url = null, sumsUrl = null, digest = null;
        var best = new Version(0, 0);
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var n = a.GetProperty("name").GetString() ?? "";
            if (n == "checksums.sha256") { sumsUrl = a.GetProperty("browser_download_url").GetString(); continue; }
            // A stable release build ("ffmpeg-n7.1-latest-win64-gpl-7.1.zip"), newest version wins. Not "shared", not master.
            var m = System.Text.RegularExpressions.Regex.Match(n, @"^ffmpeg-n(\d+)\.(\d+)-latest-win64-gpl-\1\.\2\.zip$");
            if (!m.Success) continue;
            var v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
            if (v < best) continue;
            best = v;
            name = n;
            url = a.GetProperty("browser_download_url").GetString();
            digest = a.TryGetProperty("digest", out var d) && d.GetString() is { } ds && ds.StartsWith("sha256:") ? ds[7..] : null;
        }
        if (url is null || name is null) throw new InvalidOperationException(L.P("Hindi makita ang recorder engine online. Subukan ulit mamaya.", "Can't find the recorder engine online. Try again later."));
        if (digest is null && sumsUrl is not null)
            foreach (var line in (await Http.GetStringAsync(sumsUrl, ct)).Split('\n'))
            {
                var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && parts[1].TrimStart('*') == name) digest = parts[0];
            }
        if (digest is null) throw new InvalidOperationException(L.P("Walang checksum ang recorder engine.", "The recorder engine has no checksum."));

        Directory.CreateDirectory(Dir);
        var zip = Path.Combine(Dir, "download.zip");
        using (var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            r.EnsureSuccessStatusCode();
            var total = r.Content.Headers.ContentLength ?? 0;
            await using var s = await r.Content.ReadAsStreamAsync(ct);
            await using var f = File.Create(zip);
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await s.ReadAsync(buf, ct)) > 0)
            {
                await f.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report(done / (double)total);
            }
        }
        string hash;
        await using (var f = File.OpenRead(zip)) hash = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
        if (!hash.Equals(digest, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(zip);
            throw new InvalidDataException(L.P("Sira ang na-download na recorder engine (hindi tugma ang checksum).", "The downloaded recorder engine is damaged (checksum mismatch)."));
        }
        // Only ffmpeg.exe and its license are kept; the rest of the package isn't needed.
        using (var archive = ZipFile.OpenRead(zip))
            foreach (var e in archive.Entries)
                if (e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) || e.Name.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase))
                    e.ExtractToFile(Path.Combine(Dir, e.Name), overwrite: true);
        File.Delete(zip);
        await File.WriteAllTextAsync(Path.Combine(Dir, "SOURCE.txt"), $"FFmpeg {name} from https://github.com/{SourceRepo} (GPL). Source code: https://ffmpeg.org/download.html", ct);
        if (!IsReady) throw new InvalidDataException("ffmpeg.exe missing from the download.");
    }

    /// <summary>Runs ffmpeg and returns its exit code and everything it printed.</summary>
    public static async Task<(int code, string output)> RunAsync(string args, TimeSpan timeout, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(ExePath, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = true,
            StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg didn't start");
        var err = p.StandardError.ReadToEndAsync(ct);
        var outp = p.StandardOutput.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            return (-1, "timeout");
        }
        return (p.ExitCode, await err + await outp);
    }

    public static async Task<List<string>> ListMicsAsync()
    {
        if (!IsReady) return new();
        var (_, output) = await RunAsync("-hide_banner -list_devices true -f dshow -i dummy", TimeSpan.FromSeconds(15));
        return RecorderPlan.ParseDshowAudio(output);
    }

    /// <summary>Finds the lightest way to record on this PC (graphics-chip encoder first, CPU last).</summary>
    public static async Task<VideoPipeline?> ProbeAsync(int monitor, int fps, bool light720, IProgress<string>? status, CancellationToken ct)
    {
        foreach (var p in RecorderPlan.CandidatesFor(light720))
        {
            status?.Report(L.P($"Sinusubukan: {p.Label}...", $"Trying: {p.Label}..."));
            var (code, output) = await RunAsync(RecorderPlan.ProbeArgs(p, monitor, fps, light720), TimeSpan.FromSeconds(20), ct);
            if (code == 0) return p;
            CrashLog.Write($"Recorder probe {p.Id} failed", new Exception(output.Length > 600 ? output[^600..] : output));
        }
        return null;
    }
}
