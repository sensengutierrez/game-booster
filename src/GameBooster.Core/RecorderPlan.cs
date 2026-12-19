using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GameBooster.Core;

public enum RecordMode { Record, Live, Both }

/// <summary>What the person picked on the Record tab, plus the audio pipe the app opened.</summary>
public sealed record RecordOptions
{
    public RecordMode Mode { get; init; } = RecordMode.Record;
    public int Monitor { get; init; }
    public int Fps { get; init; } = 30;
    /// <summary>Scale to 720p (lighter file and stream). Off = the screen's own size.</summary>
    public bool Light720 { get; init; }
    /// <summary>Named pipe that carries the PC's sound (WASAPI loopback), or null for none.</summary>
    public string? AudioPipe { get; init; }
    public string AudioFormat { get; init; } = "f32le";
    public int AudioRate { get; init; } = 48000;
    public int AudioChannels { get; init; } = 2;
    /// <summary>DirectShow name of the microphone, or null for none.</summary>
    public string? MicName { get; init; }
    public string? OutFile { get; init; }
    /// <summary>Full RTMP address: server + "/" + stream key.</summary>
    public string? RtmpUrl { get; init; }
    public int LiveKbps { get; init; } = 4500;
}

/// <summary>One way to capture and encode: which H.264 encoder, and whether frames stay on the GPU.</summary>
public sealed record VideoPipeline(string Id, string Encoder, bool ZeroCopy, bool Gdi = false)
{
    public string Label => Encoder switch
    {
        "h264_nvenc" => "NVIDIA NVENC",
        "h264_amf" => "AMD AMF",
        "h264_qsv" => "Intel Quick Sync",
        "h264_mf" => "Windows Media Foundation",
        _ => "CPU (x264)",
    } + (ZeroCopy ? ", GPU copy" : "");
}

/// <summary>
/// Builds the ffmpeg command lines for the screen recorder. Pure text, so it is unit tested.
/// Capture is Desktop Duplication (ddagrab: the GPU copies the screen), encode is the graphics chip's
/// own H.264 encoder when there is one, so the CPU stays free for the game.
/// </summary>
public static class RecorderPlan
{
    /// <summary>Tried in this order; the first one that works on this PC is kept.</summary>
    public static readonly VideoPipeline[] Candidates =
    {
        new("nvenc-gpu", "h264_nvenc", true),
        new("amf-gpu", "h264_amf", true),
        new("qsv-gpu", "h264_qsv", true),
        new("nvenc", "h264_nvenc", false),
        new("amf", "h264_amf", false),
        new("qsv", "h264_qsv", false),
        new("mf", "h264_mf", false),
        new("x264", "libx264", false),
        new("x264-gdi", "libx264", false, Gdi: true),
    };

    public static IEnumerable<VideoPipeline> CandidatesFor(bool light720) =>
        Candidates.Where(c => !(light720 && c.ZeroCopy)); // scaling needs the frames in memory

    public static VideoPipeline? Find(string? id) => Candidates.FirstOrDefault(c => c.Id == id);

    /// <summary>Bitrate for recording to a file: high enough that text and effects stay sharp.</summary>
    public static int RecordKbps(bool light720, int fps) => light720 ? (fps > 30 ? 9000 : 6000) : (fps > 30 ? 18000 : 12000);

    public static string RtmpUrl(string server, string key)
    {
        server = server.Trim();
        key = key.Trim();
        if (key.Length == 0) return server;
        return server.TrimEnd('/') + "/" + key;
    }

    public static bool LooksLikeRtmp(string url) =>
        url.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("rtmps://", StringComparison.OrdinalIgnoreCase);

    private static string I(int v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>The filter that makes the video stream labelled [v].</summary>
    public static string VideoFilter(VideoPipeline p, RecordOptions o)
    {
        var scale = o.Light720 ? ",scale=-2:720:flags=bicubic" : "";
        if (p.Gdi) return $"[0:v]{scale.TrimStart(',')}{(scale.Length > 0 ? "," : "")}format=yuv420p[v]";
        var grab = $"ddagrab=output_idx={I(o.Monitor)}:framerate={I(o.Fps)}:draw_mouse=1";
        if (p.ZeroCopy)
            return p.Encoder == "h264_qsv"
                ? grab + ",hwmap=derive_device=qsv,format=qsv,vpp_qsv=format=nv12[v]"
                : grab + "[v]";
        return grab + ",hwdownload,format=bgra" + scale + ",format=nv12[v]";
    }

    public static string EncoderArgs(VideoPipeline p, RecordOptions o)
    {
        var live = o.Mode != RecordMode.Record;
        var k = live ? Math.Clamp(o.LiveKbps, 1000, 20000) : RecordKbps(o.Light720, o.Fps);
        var max = live ? k : k * 3 / 2;
        var rate = $"-b:v {I(k)}k -maxrate {I(max)}k -bufsize {I(k * 2)}k -g {I(o.Fps * 2)}";
        return p.Encoder switch
        {
            "h264_nvenc" => $"-c:v h264_nvenc -preset p4 -tune hq -rc {(live ? "cbr" : "vbr")} {rate} -bf 0",
            "h264_amf" => $"-c:v h264_amf -usage transcoding -quality balanced -rc {(live ? "cbr" : "vbr_peak")} {rate}",
            "h264_qsv" => $"-c:v h264_qsv -preset veryfast {rate} -bf 0",
            "h264_mf" => $"-c:v h264_mf -hw_encoding 1 {rate}",
            _ => live
                ? $"-c:v libx264 -preset veryfast {rate} -pix_fmt yuv420p"
                : $"-c:v libx264 -preset veryfast -crf 20 -maxrate {I(k)}k -bufsize {I(k * 2)}k -g {I(o.Fps * 2)} -pix_fmt yuv420p",
        };
    }

    private static string Q(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";

    /// <summary>The full ffmpeg command line (without the exe).</summary>
    public static string BuildArgs(VideoPipeline p, RecordOptions o)
    {
        var sb = new StringBuilder("-hide_banner -loglevel warning -stats -y ");
        var input = 0;
        if (p.Gdi)
        {
            sb.Append($"-f gdigrab -framerate {I(o.Fps)} -draw_mouse 1 -i desktop ");
            input++;
        }
        var audio = new List<int>();
        if (o.AudioPipe is not null)
        {
            sb.Append($"-thread_queue_size 4096 -f {o.AudioFormat} -ar {I(o.AudioRate)} -ac {I(o.AudioChannels)} -i {Q(@"\\.\pipe\" + o.AudioPipe)} ");
            audio.Add(input++);
        }
        if (o.MicName is not null)
        {
            sb.Append($"-thread_queue_size 4096 -f dshow -audio_buffer_size 50 -i {Q("audio=" + o.MicName)} ");
            audio.Add(input++);
        }

        var graph = VideoFilter(p, o);
        if (audio.Count == 2)
            graph += $";[{I(audio[0])}:a][{I(audio[1])}:a]amix=inputs=2:duration=longest:normalize=0[a]";
        sb.Append("-filter_complex ").Append(Q(graph)).Append(" -map \"[v]\" ");
        if (audio.Count == 2) sb.Append("-map \"[a]\" ");
        else if (audio.Count == 1) sb.Append($"-map {I(audio[0])}:a ");

        sb.Append(EncoderArgs(p, o)).Append(' ');
        if (audio.Count > 0) sb.Append("-c:a aac -b:a 160k -ar 48000 ");

        switch (o.Mode)
        {
            case RecordMode.Record:
                sb.Append("-f matroska ").Append(Q(o.OutFile ?? "out.mkv"));
                break;
            case RecordMode.Live:
                sb.Append("-f flv -flvflags no_duration_filesize ").Append(Q(o.RtmpUrl ?? ""));
                break;
            default:
                // One encode, two outputs. If the live stream drops, the recording keeps going.
                sb.Append("-flags +global_header -f tee ")
                  .Append(Q($"[f=matroska]{TeeEscape(o.OutFile ?? "out.mkv")}|[f=flv:onfail=ignore:flvflags=no_duration_filesize]{TeeEscape(o.RtmpUrl ?? "")}"));
                break;
        }
        return sb.ToString();
    }

    /// <summary>The tee muxer treats \ | [ ] ' as special. Windows takes / in paths.</summary>
    public static string TeeEscape(string s)
    {
        s = s.Replace('\\', '/');
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (c is '|' or '[' or ']' or '\'') sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>A 2-second test encode that writes nothing. Exit code 0 means this pipeline works here.</summary>
    public static string ProbeArgs(VideoPipeline p, int monitor, int fps, bool light720)
    {
        var o = new RecordOptions { Monitor = monitor, Fps = fps, Light720 = light720 };
        var pre = p.Gdi ? $"-f gdigrab -framerate {I(fps)} -i desktop " : "";
        return $"-hide_banner -loglevel error {pre}-filter_complex {Q(VideoFilter(p, o))} -map \"[v]\" {EncoderArgs(p, o)} -t 2 -f null -";
    }

    /// <summary>Turns the crash-safe .mkv into a normal .mp4 without re-encoding (takes seconds).</summary>
    public static string RemuxArgs(string mkv, string mp4) =>
        $"-hide_banner -loglevel error -y -i {Q(mkv)} -map 0 -c copy -movflags +faststart {Q(mp4)}";

    /// <summary>Microphone names from "ffmpeg -list_devices true -f dshow -i dummy".</summary>
    public static List<string> ParseDshowAudio(string output) =>
        Regex.Matches(output, "\"([^\"]+)\"\\s+\\(audio\\)").Select(m => m.Groups[1].Value).Distinct().ToList();

    /// <summary>Reads "time=00:01:23.45" and "fps=30" from ffmpeg's progress line.</summary>
    public static (TimeSpan? time, double? fps) ParseProgress(string line)
    {
        TimeSpan? t = null;
        double? f = null;
        var mt = Regex.Match(line, @"time=(\d+):(\d+):(\d+(?:\.\d+)?)");
        if (mt.Success)
            t = TimeSpan.FromHours(int.Parse(mt.Groups[1].Value)) + TimeSpan.FromMinutes(int.Parse(mt.Groups[2].Value))
                + TimeSpan.FromSeconds(double.Parse(mt.Groups[3].Value, CultureInfo.InvariantCulture));
        var mf = Regex.Match(line, @"fps=\s*(\d+(?:\.\d+)?)");
        if (mf.Success) f = double.Parse(mf.Groups[1].Value, CultureInfo.InvariantCulture);
        return (t, f);
    }
}
