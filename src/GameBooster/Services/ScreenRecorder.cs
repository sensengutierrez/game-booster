using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using GameBooster.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace GameBooster.Services;

/// <summary>
/// The PC's own sound (what you hear), sent to ffmpeg through a named pipe.
/// Windows sends nothing while it's quiet, so silence is filled in to keep sound and video in step.
/// </summary>
internal sealed class LoopbackPipe : IDisposable
{
    private readonly WasapiLoopbackCapture _cap = new();
    private readonly NamedPipeServerStream _pipe;
    private readonly object _lock = new();
    private readonly Stopwatch _clock = new();
    private long _written;
    private CancellationTokenSource? _cts;
    private volatile bool _broken;

    public string Name { get; } = "GameBoosterAudio_" + Guid.NewGuid().ToString("N")[..8];
    public WaveFormat Format => _cap.WaveFormat;

    public string FfmpegFormat => Format.BitsPerSample switch
    {
        16 => "s16le",
        24 => "s24le",
        32 when Format.Encoding == WaveFormatEncoding.Pcm => "s32le",
        _ => "f32le", // shared-mode mix format is 32-bit float on nearly every PC
    };

    public LoopbackPipe()
    {
        _pipe = new NamedPipeServerStream(Name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 1 << 20);
    }

    /// <summary>Waits for ffmpeg to open the pipe, then starts sending sound.</summary>
    public async Task StartAsync(CancellationToken ct)
    {
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(TimeSpan.FromSeconds(20));
        await _pipe.WaitForConnectionAsync(t.Token);
        _cap.DataAvailable += (_, e) => Write(e.Buffer, e.BytesRecorded, real: true);
        _clock.Start();
        _cap.StartRecording();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(async () =>
        {
            var zeros = new byte[Format.AverageBytesPerSecond / 10];
            while (!token.IsCancellationRequested && !_broken)
            {
                await Task.Delay(20, token).ContinueWith(_ => { });
                var expected = ExpectedBytes();
                long missing;
                lock (_lock) missing = expected - _written;
                // More than 60 ms behind: Windows went quiet. Fill with silence.
                if (missing > Format.AverageBytesPerSecond * 6 / 100)
                    while (missing > 0 && !_broken)
                    {
                        var n = (int)Math.Min(missing, zeros.Length);
                        n -= n % Format.BlockAlign;
                        if (n <= 0) break;
                        Write(zeros, n, real: false);
                        missing -= n;
                    }
            }
        }, token);
    }

    private long ExpectedBytes()
    {
        var b = (long)(_clock.Elapsed.TotalSeconds * Format.AverageBytesPerSecond);
        return b - b % Format.BlockAlign;
    }

    private void Write(byte[] buf, int count, bool real)
    {
        if (_broken || count <= 0) return;
        lock (_lock)
        {
            // Real sound arriving after we filled silence: skip what is already covered, so sound never runs ahead.
            if (real && _written > ExpectedBytes() + Format.AverageBytesPerSecond / 10) return;
            try
            {
                _pipe.Write(buf, 0, count);
                _written += count;
            }
            catch
            {
                _broken = true; // ffmpeg closed
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _cap.StopRecording(); } catch { }
        _cap.Dispose();
        lock (_lock)
        {
            try { _pipe.Dispose(); } catch { }
            _broken = true;
        }
    }
}

public sealed record RecordResult(bool Ok, string? File, string Message);

/// <summary>Runs one recording or live stream: ffmpeg + the sound pipe, then saves a normal .mp4.</summary>
public sealed class ScreenRecorder
{
    private Process? _ff;
    private LoopbackPipe? _audio;
    private string? _mkv;
    private RecordOptions? _opt;
    private bool _stopping;
    private readonly Queue<string> _log = new();
    private readonly Stopwatch _since = new();

    public bool IsRunning => _ff is { HasExited: false };
    public RecordMode? Mode => _opt?.Mode;
    public TimeSpan Elapsed => _since.Elapsed;
    public double? Fps { get; private set; }
    public long FileBytes => _mkv is not null && File.Exists(_mkv) ? new FileInfo(_mkv).Length : 0;

    /// <summary>Raised on the UI thread when ffmpeg ends without Stop (stream refused, disk full...).</summary>
    public event Action<RecordResult>? Ended;

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Game Booster");

    public async Task StartAsync(RecordOptions options, VideoPipeline pipeline, bool systemAudio, string folder)
    {
        if (IsRunning) return;
        _stopping = false;
        _log.Clear();
        Fps = null;
        if (options.Mode != RecordMode.Live)
        {
            Directory.CreateDirectory(folder);
            _mkv = Path.Combine(folder, $"GameBooster-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.mkv");
            options = options with { OutFile = _mkv };
        }
        else _mkv = null;

        if (systemAudio)
        {
            try
            {
                _audio = new LoopbackPipe();
                options = options with
                {
                    AudioPipe = _audio.Name, AudioFormat = _audio.FfmpegFormat,
                    AudioRate = _audio.Format.SampleRate, AudioChannels = _audio.Format.Channels,
                };
            }
            catch (Exception ex)
            {
                CrashLog.Write("Recorder: no system audio", ex);
                _audio?.Dispose();
                _audio = null;
            }
        }
        _opt = options;

        var psi = new ProcessStartInfo(FfmpegTool.ExePath, RecorderPlan.BuildArgs(pipeline, options))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        _ff = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg didn't start");
        _ff.EnableRaisingEvents = true;
        var ff = _ff;
        _ = Task.Run(async () =>
        {
            string? line;
            while ((line = await ff.StandardError.ReadLineAsync()) is not null)
            {
                var (_, fps) = RecorderPlan.ParseProgress(line);
                if (fps is not null) Fps = fps;
                else lock (_log) { _log.Enqueue(line); while (_log.Count > 12) _log.Dequeue(); }
            }
        });
        _ = ff.StandardOutput.ReadToEndAsync();
        ff.Exited += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(async () =>
        {
            if (_stopping || ff != _ff) return;
            var r = await FinishAsync(ff);
            Ended?.Invoke(r with { Ok = false, Message = L.P("Huminto ang recording: ", "Recording stopped: ") + LastError() + (r.File is not null ? "\n" + L.P("Na-save ang naunang bahagi.", "The part before that was saved.") : "") });
        });
        _since.Restart();
        if (_audio is not null)
        {
            try { await _audio.StartAsync(CancellationToken.None); }
            catch (Exception ex)
            {
                CrashLog.Write("Recorder: audio pipe", ex);
                if (ff.HasExited) throw new InvalidOperationException(LastError());
            }
        }
        await Task.Delay(1500);
        if (ff.HasExited && !_stopping) throw new InvalidOperationException(LastError());
    }

    private string LastError()
    {
        lock (_log)
        {
            var lines = _log.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            return lines.Count == 0 ? L.P("hindi alam ang dahilan", "unknown reason") : string.Join("\n", lines.TakeLast(3));
        }
    }

    /// <summary>Stops cleanly (ffmpeg finishes the file), then turns it into an .mp4.</summary>
    public async Task<RecordResult> StopAsync()
    {
        var ff = _ff;
        if (ff is null) return new RecordResult(false, null, "");
        _stopping = true;
        try
        {
            if (!ff.HasExited)
            {
                await ff.StandardInput.WriteAsync('q');
                await ff.StandardInput.FlushAsync();
            }
        }
        catch { }
        using (var t = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            try { await ff.WaitForExitAsync(t.Token); }
            catch (OperationCanceledException) { try { ff.Kill(true); } catch { } }
        }
        return await FinishAsync(ff);
    }

    private async Task<RecordResult> FinishAsync(Process ff)
    {
        _since.Stop();
        _audio?.Dispose();
        _audio = null;
        _ff = null;
        ff.Dispose();
        var mkv = _mkv;
        _mkv = null;
        if (mkv is null || !File.Exists(mkv)) return new RecordResult(true, null, L.P("Tapos ang live.", "Live ended."));
        if (new FileInfo(mkv).Length < 1024)
        {
            try { File.Delete(mkv); } catch { }
            return new RecordResult(false, null, L.P("Walang na-record.", "Nothing was recorded."));
        }
        var mp4 = Path.ChangeExtension(mkv, ".mp4");
        var (code, _) = await FfmpegTool.RunAsync(RecorderPlan.RemuxArgs(mkv, mp4), TimeSpan.FromMinutes(10));
        if (code == 0 && File.Exists(mp4) && new FileInfo(mp4).Length > 0)
        {
            try { File.Delete(mkv); } catch { }
            return new RecordResult(true, mp4, L.P("Na-save: ", "Saved: ") + mp4);
        }
        // The .mkv plays fine in most players; keep it rather than lose the video.
        return new RecordResult(true, mkv, L.P("Na-save (MKV): ", "Saved (MKV): ") + mkv);
    }
}
