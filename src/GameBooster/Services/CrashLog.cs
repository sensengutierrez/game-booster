using System.IO;

namespace GameBooster.Services;

/// <summary>
/// Writes errors to %LocalAppData%\GameBooster\crash.log, so a sudden close can be explained.
/// A run marker tells the next start whether the last run ended without a normal exit.
/// </summary>
public static class CrashLog
{
    private static string Dir => App.DataDir;
    public static string LogPath => Path.Combine(Dir, "crash.log");
    private static string MarkerPath => Path.Combine(Dir, "running.marker");
    private static string FatalPath => Path.Combine(Dir, "last-fatal.txt");

    public static void Write(string where, Exception? ex, bool fatal = false)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] v{Updater.Current} {where}{(fatal ? " (FATAL)" : "")}\r\n{ex}\r\n\r\n";
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > 512 * 1024) File.Delete(LogPath); // keep it small
            File.AppendAllText(LogPath, text);
            if (fatal) File.WriteAllText(FatalPath, $"{ex?.GetType().Name}: {ex?.Message}");
        }
        catch { /* never crash while logging a crash */ }
    }

    /// <summary>Call at start. Returns why the last run stopped, if it stopped because of an error.</summary>
    public static string? StartRun()
    {
        string? last = null;
        try
        {
            Directory.CreateDirectory(Dir);
            if (File.Exists(FatalPath)) { last = File.ReadAllText(FatalPath); File.Delete(FatalPath); }
            else if (File.Exists(MarkerPath)) Write("Last run did not exit normally (closed by Windows, Task Manager or power off)", null);
            File.WriteAllText(MarkerPath, DateTime.Now.ToString("o"));
        }
        catch { }
        return last;
    }

    /// <summary>Call on a normal exit.</summary>
    public static void EndRun()
    {
        try { File.Delete(MarkerPath); } catch { }
    }
}
