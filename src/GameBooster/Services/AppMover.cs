using System.Diagnostics;
using System.IO;
using GameBooster.Core;

namespace GameBooster.Services;

public sealed record MoveProgress(long Done, long Total, string File);

/// <summary>
/// Moves a game or app folder to another drive and leaves a junction (a folder link) in its
/// old place, so Windows, shortcuts, launchers and saves still find it at the same path.
/// Order: check, rename (proves nothing is open), copy, verify, link, delete the old copy.
/// Any failure before the link is made puts everything back the way it was.
/// </summary>
public static class AppMover
{
    private static string ListPath => Path.Combine(App.DataDir, "moved.json");

    public static MovedList Load() => JsonStore.Load<MovedList>(ListPath);
    private static void Save(MovedList l) => JsonStore.Save(ListPath, l);

    public static IEnumerable<DriveInfo> TargetDrives(string sourceFolder)
    {
        var src = Path.GetPathRoot(sourceFolder) ?? "";
        foreach (var d in DriveInfo.GetDrives())
        {
            bool ok;
            try { ok = d.IsReady && d.DriveType == DriveType.Fixed; } catch { ok = false; }
            if (ok && !string.Equals(d.RootDirectory.FullName, src, StringComparison.OrdinalIgnoreCase)) yield return d;
        }
    }

    public static bool IsLink(string folder)
    {
        try { return new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint); }
        catch { return false; }
    }

    /// <summary>Total size of a folder. Stops at links inside it (they are reported as a problem).</summary>
    public static (long bytes, int files, bool hasLinks) Measure(string folder, CancellationToken ct = default)
    {
        long bytes = 0; int files = 0; bool links = false;
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(folder));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var d = stack.Pop();
            FileSystemInfo[] entries;
            try { entries = d.GetFileSystemInfos(); } catch { continue; }
            foreach (var e in entries)
            {
                if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) { links = true; continue; }
                if (e is DirectoryInfo sub) stack.Push(sub);
                else if (e is FileInfo f) { bytes += f.Length; files++; }
            }
        }
        return (bytes, files, links);
    }

    /// <summary>Names of running programs that live inside the folder.</summary>
    public static List<string> RunningInside(params string[] folders)
    {
        var hits = new List<string>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var path = Native.GetProcessPath(p.Id);
                if (path is not null && folders.Any(f => MoveRules.IsInside(path, f)))
                    hits.Add(p.ProcessName);
            }
            catch { }
            finally { p.Dispose(); }
        }
        return hits.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool NeedsAdmin(string folder)
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return new[] { pf, pf86, pd }.Any(x => x.Length > 0 && MoveRules.IsInside(folder, x));
    }

    /// <summary>Returns null when everything is fine, or the reason it can't start.</summary>
    public static string? PreCheck(string folder, DriveInfo target)
    {
        folder = folder.TrimEnd('\\');
        var why = MoveRules.WhyNot(folder,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (why is not null) return why;
        if (!Directory.Exists(folder)) return L.P("Wala na ang folder.", "The folder no longer exists.");
        if (IsLink(folder)) return L.P("Nailipat na ang folder na ito (link na lang ito).", "This folder was already moved (it is a link now).");
        if (NeedsAdmin(folder) && !Admin.IsAdmin())
            return L.P("Kailangan ng admin para sa folder na ito. Pindutin ang Run as Admin sa taas, tapos subukan ulit.",
                       "This folder needs admin. Press Run as Admin at the top, then try again.");
        var running = RunningInside(folder);
        if (running.Count > 0)
            return L.P($"Bukas pa ang: {string.Join(", ", running)}. Isara muna (pati ang launcher) bago ilipat.",
                       $"Still running: {string.Join(", ", running)}. Close it (and its launcher) first.");
        return null;
    }

    public static async Task<MovedFolder> MoveAsync(string folder, DriveInfo target, IProgress<MoveProgress> progress, CancellationToken ct)
    {
        folder = folder.TrimEnd('\\');
        if (PreCheck(folder, target) is { } why) throw new InvalidOperationException(why);

        var (bytes, _, links) = await Task.Run(() => Measure(folder, ct), ct);
        if (links)
            throw new InvalidOperationException(LinkInsideMessage(folder));
        if (!MoveRules.EnoughSpace(bytes, target.AvailableFreeSpace))
            throw new InvalidOperationException(L.P(
                $"Kulang ang space sa {target.Name}: kailangan {Gb(bytes + (1L << 30))}, may {Gb(target.AvailableFreeSpace)} lang.",
                $"Not enough space on {target.Name}: needs {Gb(bytes + (1L << 30))}, has {Gb(target.AvailableFreeSpace)}."));

        var dest = MoveRules.TargetFor(folder, target.RootDirectory.FullName);
        if (Leftover(folder, target) is { } left && left.bytes < 0)
            throw new InvalidOperationException(L.P($"Ginagamit ang {dest} ng isa pang nailipat na folder.", $"{dest} is used by another moved folder."));
        if (Directory.Exists(dest) && !Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories).Any())
            TryDelete(dest); // only empty folders left from an earlier try
        if (Directory.Exists(dest) && Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories).Any())
            throw new InvalidOperationException(L.P($"May laman na ang {dest}. Ilipat o burahin muna iyon.", $"{dest} is not empty. Move or delete it first."));

        // Renaming fails if any file inside is open, which proves the game is really closed.
        var parked = folder + ".gbmove";
        if (Directory.Exists(parked)) throw new InvalidOperationException(L.P($"May naiwang {parked}. Tingnan muna ito.", $"{parked} is left over. Check it first."));
        try { Directory.Move(folder, parked); }
        catch (Exception ex)
        {
            throw new InvalidOperationException(L.P("May bukas pang file sa folder (o kulang sa permiso). Isara ang laro at launcher nito, tapos subukan ulit.\n",
                "A file in the folder is still open (or no permission). Close the game and its launcher, then try again.\n") + ex.Message);
        }

        try
        {
            await Task.Run(() => CopyTree(parked, dest, bytes, progress, ct), ct);
            if (!SameFiles(parked, dest))
                throw new IOException(L.P("Hindi tugma ang kopya sa orihinal.", "The copy doesn't match the original."));
            MakeJunction(folder, dest);
        }
        catch
        {
            // Put it all back.
            TryDelete(dest);
            CleanEmptyParents(dest);
            if (IsLink(folder)) Directory.Delete(folder);
            if (!Directory.Exists(folder)) Directory.Move(parked, folder);
            throw;
        }

        // The link works: the old copy can go.
        await Task.Run(() => TryDelete(parked));

        var item = new MovedFolder { Original = folder, Target = dest, Bytes = bytes, MovedAt = DateTime.Now };
        var list = Load();
        list.Items.RemoveAll(i => string.Equals(i.Original, folder, StringComparison.OrdinalIgnoreCase));
        list.Items.Add(item);
        Save(list);
        return item;
    }

    /// <summary>Brings a moved folder back to where it was and removes the link.</summary>
    public static async Task MoveBackAsync(MovedFolder m, IProgress<MoveProgress> progress, CancellationToken ct)
    {
        if (!Directory.Exists(m.Target)) throw new InvalidOperationException(L.P($"Wala ang {m.Target}. Nakasaksak ba ang drive?", $"{m.Target} is missing. Is the drive connected?"));
        if (Directory.Exists(m.Original) && !IsLink(m.Original))
            throw new InvalidOperationException(L.P("May totoong folder na ulit sa dating lugar. Hindi ko ito gagalawin.", "A real folder is already back at the old place. Leaving it alone."));
        if (NeedsAdmin(m.Original) && !Admin.IsAdmin())
            throw new InvalidOperationException(L.P("Kailangan ng admin. Pindutin ang Run as Admin sa taas.", "Needs admin. Press Run as Admin at the top."));
        var running = RunningInside(m.Original, m.Target);
        if (running.Count > 0)
            throw new InvalidOperationException(L.P($"Bukas pa ang: {string.Join(", ", running)}. Isara muna.", $"Still running: {string.Join(", ", running)}. Close it first."));

        var (bytes, _, _) = await Task.Run(() => Measure(m.Target, ct), ct);
        var home = new DriveInfo(Path.GetPathRoot(m.Original)!);
        if (!MoveRules.EnoughSpace(bytes, home.AvailableFreeSpace))
            throw new InvalidOperationException(L.P($"Kulang ang space sa {home.Name} para ibalik ({Gb(bytes)}).", $"Not enough space on {home.Name} to move it back ({Gb(bytes)})."));

        var back = m.Original + ".gbback";
        TryDelete(back);
        try
        {
            await Task.Run(() => CopyTree(m.Target, back, bytes, progress, ct), ct);
            if (!SameFiles(m.Target, back)) throw new IOException(L.P("Hindi tugma ang kopya.", "The copy doesn't match."));
        }
        catch
        {
            TryDelete(back);
            throw;
        }

        if (IsLink(m.Original)) Directory.Delete(m.Original); // removes only the link
        try { Directory.Move(back, m.Original); }
        catch
        {
            MakeJunction(m.Original, m.Target); // keep the game working from the other drive
            throw;
        }
        await Task.Run(() => { TryDelete(m.Target); CleanEmptyParents(m.Target); });

        var list = Load();
        list.Items.RemoveAll(i => string.Equals(i.Original, m.Original, StringComparison.OrdinalIgnoreCase));
        Save(list);
    }

    /// <summary>
    /// A copy left on the target drive by an earlier try (for example a move that was stopped, or
    /// an older version that moved only part of the game). Returns null when there is none,
    /// bytes = -1 when it belongs to a folder that is still moved (never offered for delete).
    /// </summary>
    public static (string path, long bytes)? Leftover(string folder, DriveInfo target)
    {
        var dest = MoveRules.TargetFor(folder.TrimEnd('\\'), target.RootDirectory.FullName);
        if (!Directory.Exists(dest)) return null;
        if (Load().Items.Any(i => MoveRules.IsInside(i.Target, dest) || MoveRules.IsInside(dest, i.Target))) return (dest, -1);
        if (!Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories).Any()) return null;
        return (dest, Measure(dest).bytes);
    }

    /// <summary>Deletes a leftover copy inside "GameBooster Moved" (and nothing outside it).</summary>
    public static void ClearLeftover(string path)
    {
        if (!path.Contains("\\GameBooster Moved\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Not a Game Booster folder.");
        if (Load().Items.Any(i => MoveRules.IsInside(i.Target, path) || MoveRules.IsInside(path, i.Target))) throw new InvalidOperationException("Still in use by a moved folder.");
        TryDelete(path);
        CleanEmptyParents(path);
    }

    /// <summary>Removes folders left empty above a path, up to "GameBooster Moved".</summary>
    private static void CleanEmptyParents(string path)
    {
        var d = Path.GetDirectoryName(path.TrimEnd('\\'));
        while (d is not null && d.Contains("\\GameBooster Moved", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
                else if (Directory.Exists(d)) break;
            }
            catch { break; }
            if (d.EndsWith("\\GameBooster Moved", StringComparison.OrdinalIgnoreCase)) break;
            d = Path.GetDirectoryName(d);
        }
    }

    /// <summary>Drops records of folders that were deleted.</summary>
    public static void Forget(IEnumerable<string> deleted)
    {
        var gone = deleted.ToList();
        var list = Load();
        if (list.Items.RemoveAll(i => gone.Any(g => MoveRules.IsInside(i.Original, g) || MoveRules.IsInside(i.Target, g))) > 0) Save(list);
    }

    /// <summary>Drops records whose link is gone (for example the user moved it back by hand).</summary>
    public static MovedList Cleaned()
    {
        var list = Load();
        var n = list.Items.RemoveAll(i => !IsLink(i.Original) && !Directory.Exists(i.Target));
        if (n > 0) Save(list);
        return list;
    }

    // ---------- helpers ----------

    private static void CopyTree(string from, string to, long total, IProgress<MoveProgress> progress, CancellationToken ct)
    {
        long done = 0;
        var buffer = new byte[1 << 20];
        var stack = new Stack<(DirectoryInfo src, string dst)>();
        stack.Push((new DirectoryInfo(from), to));
        while (stack.Count > 0)
        {
            var (src, dst) = stack.Pop();
            Directory.CreateDirectory(dst);
            foreach (var e in src.GetFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                var target = Path.Combine(dst, e.Name);
                if (e is DirectoryInfo d) { stack.Push((d, target)); continue; }
                var f = (FileInfo)e;
                using (var input = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    int n;
                    var lastReport = 0L;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, n);
                        done += n;
                        if (done - lastReport > (8 << 20)) { lastReport = done; progress.Report(new MoveProgress(done, total, f.Name)); }
                    }
                }
                var t = new FileInfo(target);
                t.CreationTimeUtc = f.CreationTimeUtc;
                t.LastWriteTimeUtc = f.LastWriteTimeUtc;
                t.Attributes = f.Attributes;
                progress.Report(new MoveProgress(done, total, f.Name));
            }
            new DirectoryInfo(dst).Attributes = src.Attributes & ~FileAttributes.ReparsePoint;
        }
    }

    /// <summary>Every file has a copy with the same size.</summary>
    private static bool SameFiles(string a, string b)
    {
        var fa = Directory.EnumerateFiles(a, "*", SearchOption.AllDirectories).ToList();
        var fb = Directory.EnumerateFiles(b, "*", SearchOption.AllDirectories).Count();
        if (fa.Count != fb) return false;
        foreach (var f in fa)
        {
            var other = Path.Combine(b, Path.GetRelativePath(a, f));
            if (!File.Exists(other) || new FileInfo(other).Length != new FileInfo(f).Length) return false;
        }
        return true;
    }

    private static void MakeJunction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit(15000);
        if (p.ExitCode != 0 || !IsLink(link))
            throw new IOException(L.P("Hindi nagawa ang link: ", "Couldn't make the link: ") + err.Trim());
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            if (IsLink(folder)) { Directory.Delete(folder); return; }
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
            Directory.Delete(folder, true);
        }
        catch { }
    }

    /// <summary>Explains a link found inside a folder, and what to do when it is one of our own moves.</summary>
    public static string LinkInsideMessage(string folder)
    {
        var ours = Load().Items.FirstOrDefault(i => MoveRules.IsInside(i.Original, folder));
        return ours is not null
            ? L.P($"Bahagi nito ({ours.Original}) ay nailipat na dati. Pindutin muna ang Ibalik doon sa \"Mga nailipat na\", tapos ilipat ulit ang buong folder.",
                  $"Part of it ({ours.Original}) was moved before. Press Move back on it under \"Moved folders\" first, then move the whole folder.")
            : L.P("May link na folder sa loob nito, kaya hindi ito ligtas ilipat.", "It has a linked folder inside, so it isn't safe to move.");
    }

    public static string Gb(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / 1048576.0:0} MB";
}
