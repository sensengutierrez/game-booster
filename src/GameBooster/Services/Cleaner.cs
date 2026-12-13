using System.IO;
using System.Runtime.InteropServices;
using GameBooster.Core;

namespace GameBooster.Services;

/// <summary>One kind of junk, found by a scan. Only these exact files are deleted later.</summary>
public sealed class JunkGroup
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Info { get; init; } = "";
    public bool NeedsAdmin { get; init; }
    public bool Recommended { get; init; } = true;
    public List<string> Files { get; } = new();
    public long Bytes { get; set; }
    public bool IsRecycleBin => Key == "recycle";
}

/// <summary>
/// Finds and removes junk: temp files, caches, crash dumps, update leftovers and the Recycle Bin.
/// Only files older than a day are taken from temp folders, and files that are in use are skipped.
/// Game shader caches are left alone on purpose: deleting them makes games stutter while they rebuild.
/// </summary>
public static class JunkCleaner
{
    public static List<JunkGroup> Scan(CancellationToken ct)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var dayAgo = DateTime.Now.AddDays(-1);
        var groups = new List<JunkGroup>();

        JunkGroup G(string key, string fil, string en, string infoFil, string infoEn, bool admin = false, bool rec = true)
        {
            var g = new JunkGroup { Key = key, Name = L.P(fil, en), Info = L.P(infoFil, infoEn), NeedsAdmin = admin, Recommended = rec };
            groups.Add(g);
            return g;
        }

        var temp = G("temp", "Temporary files", "Temporary files", "Mga naiwang file ng installers at apps.", "Leftovers from installers and apps.");
        Collect(temp, Path.GetTempPath(), dayAgo, ct);

        var wtemp = G("wintemp", "Windows temp", "Windows temp", "Temp ng Windows mismo.", "Windows' own temp folder.", admin: true);
        Collect(wtemp, Path.Combine(win, "Temp"), dayAgo, ct);

        var upd = G("update", "Windows Update leftovers", "Windows Update leftovers", "Mga na-install nang update download.", "Update downloads that are already installed.", admin: true);
        Collect(upd, Path.Combine(win, "SoftwareDistribution", "Download"), DateTime.Now.AddDays(-3), ct);

        var dumps = G("dumps", "Crash reports", "Crash reports", "Mga report kapag nag-crash ang app o laro.", "Reports saved when an app or game crashed.");
        Collect(dumps, Path.Combine(local, "CrashDumps"), DateTime.MaxValue, ct);
        Collect(dumps, Path.Combine(local, "Microsoft", "Windows", "WER"), DateTime.MaxValue, ct);
        Collect(dumps, Path.Combine(win, "Minidump"), DateTime.MaxValue, ct);
        Collect(dumps, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WER"), DateTime.MaxValue, ct);

        var thumbs = G("thumbs", "Thumbnail cache", "Thumbnail cache", "Mga maliit na preview ng pictures. Gagawin ulit ng Windows.", "Small picture previews. Windows rebuilds them.");
        try
        {
            var dir = Path.Combine(local, "Microsoft", "Windows", "Explorer");
            if (Directory.Exists(dir))
                foreach (var f in Directory.EnumerateFiles(dir, "thumbcache_*.db")) Add(thumbs, f);
        }
        catch { }

        var browsers = G("browser", "Browser cache", "Browser cache",
            "Cache ng Chrome, Edge, Brave, Opera at Firefox. Hindi kasama ang passwords, history at login. Isara muna ang browser.",
            "Cache of Chrome, Edge, Brave, Opera and Firefox. Passwords, history and logins are kept. Close the browser first.");
        foreach (var root in new[]
        {
            Path.Combine(local, "Google", "Chrome", "User Data"),
            Path.Combine(local, "Microsoft", "Edge", "User Data"),
            Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Opera Software", "Opera Stable"),
            Path.Combine(local, "Opera Software", "Opera Stable"),
        })
        {
            if (!Directory.Exists(root)) continue;
            IEnumerable<string> profiles;
            try { profiles = Directory.EnumerateDirectories(root).Append(root).ToList(); } catch { continue; }
            foreach (var prof in profiles)
                foreach (var sub in new[] { Path.Combine("Cache", "Cache_Data"), "Cache", "Code Cache", "GPUCache" })
                    Collect(browsers, Path.Combine(prof, sub), DateTime.MaxValue, ct);
        }
        try
        {
            var ff = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(ff))
                foreach (var prof in Directory.EnumerateDirectories(ff)) Collect(browsers, Path.Combine(prof, "cache2"), DateTime.MaxValue, ct);
        }
        catch { }

        var bin = G("recycle", "Recycle Bin", "Recycle Bin", "Mga binura mo na. Hindi na maibabalik pagka-empty.", "Things you deleted. They can't be brought back after emptying.", rec: false);
        bin.Bytes = RecycleBinSize();

        return groups.Where(g => g.Bytes > 0 || g.NeedsAdmin).ToList();
    }

    /// <summary>Deletes the files the scan found. Returns bytes freed.</summary>
    public static long Clean(IEnumerable<JunkGroup> groups, IProgress<string>? progress, CancellationToken ct)
    {
        long freed = 0;
        foreach (var g in groups)
        {
            progress?.Report(g.Name);
            if (g.IsRecycleBin)
            {
                var before = RecycleBinSize();
                // SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND
                try { SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); } catch { }
                freed += Math.Max(0, before - RecycleBinSize());
                continue;
            }
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in g.Files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var fi = new FileInfo(f);
                    if (!fi.Exists) continue;
                    var len = fi.Length;
                    if (fi.IsReadOnly) fi.IsReadOnly = false;
                    fi.Delete();
                    freed += len;
                    if (fi.DirectoryName is { } d) dirs.Add(d);
                }
                catch { /* in use: skip */ }
            }
            // Remove folders left empty (deepest first), never the group's root folders.
            foreach (var d in dirs.OrderByDescending(x => x.Length))
                try { if (!Directory.EnumerateFileSystemEntries(d).Any() && !IsRoot(d)) Directory.Delete(d); } catch { }
        }
        return freed;
    }

    private static bool IsRoot(string d)
    {
        var n = d.TrimEnd('\\');
        return n.EndsWith("\\Temp", StringComparison.OrdinalIgnoreCase) || n.EndsWith("\\Download", StringComparison.OrdinalIgnoreCase)
            || n.EndsWith("\\Cache_Data", StringComparison.OrdinalIgnoreCase) || n.EndsWith("\\cache2", StringComparison.OrdinalIgnoreCase);
    }

    private static void Collect(JunkGroup g, string dir, DateTime olderThan, CancellationToken ct)
    {
        if (!Directory.Exists(dir) || AppMover.IsLink(dir)) return;
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(dir));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            FileSystemInfo[] items;
            try { items = stack.Pop().GetFileSystemInfos(); } catch { continue; }
            foreach (var e in items)
            {
                if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (e is DirectoryInfo sub) { stack.Push(sub); continue; }
                if (e is FileInfo f && (olderThan == DateTime.MaxValue || f.LastWriteTime < olderThan))
                {
                    // Never our own files.
                    if (f.FullName.Contains("GameBooster", StringComparison.OrdinalIgnoreCase)) continue;
                    g.Files.Add(f.FullName);
                    g.Bytes += f.Length;
                }
            }
        }
    }

    private static void Add(JunkGroup g, string file)
    {
        try { var f = new FileInfo(file); g.Files.Add(f.FullName); g.Bytes += f.Length; } catch { }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    public static long RecycleBinSize()
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBin(null, ref info) == 0 ? info.i64Size : 0;
        }
        catch { return 0; }
    }
}

/// <summary>A folder or file in the disk map, with its total size.</summary>
public sealed class DiskNode
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsFolder { get; init; }
    public long Bytes { get; set; }
    public bool Denied { get; set; }
    public List<DiskNode> Children { get; } = new();
    public DiskNode? Parent { get; init; }
}

/// <summary>Walks a drive once and keeps the size of every folder, so drilling down is instant.</summary>
public static class DiskScanner
{
    public static (DiskNode root, List<DiskNode> bigFiles) Scan(string root, IProgress<string> progress, CancellationToken ct)
    {
        var top = new DiskNode { Path = root, Name = root, IsFolder = true };
        var big = new List<DiskNode>();
        long seen = 0;
        var lastReport = DateTime.MinValue;

        long Walk(DiskNode node)
        {
            ct.ThrowIfCancellationRequested();
            FileSystemInfo[] items;
            try { items = new DirectoryInfo(node.Path).GetFileSystemInfos(); }
            catch { node.Denied = true; return 0; }
            long total = 0;
            foreach (var e in items)
            {
                if (e.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue; // links (like our moved folders) are counted where they really are
                if (e is DirectoryInfo d)
                {
                    var child = new DiskNode { Path = d.FullName, Name = d.Name, IsFolder = true, Parent = node };
                    child.Bytes = Walk(child);
                    if (child.Bytes >= 1L << 20 || child.Denied) node.Children.Add(child); // tiny folders: only counted
                    total += child.Bytes;
                }
                else if (e is FileInfo f)
                {
                    long len;
                    try { len = f.Length; } catch { continue; }
                    total += len;
                    seen += len;
                    if (len >= 50L << 20)
                    {
                        var fn = new DiskNode { Path = f.FullName, Name = f.Name, Bytes = len, Parent = node };
                        node.Children.Add(fn);
                        big.Add(fn);
                    }
                }
            }
            if (DateTime.Now - lastReport > TimeSpan.FromMilliseconds(250))
            {
                lastReport = DateTime.Now;
                progress.Report(L.P($"Sinusuri... {AppMover.Gb(seen)}  ·  {node.Path}", $"Scanning... {AppMover.Gb(seen)}  ·  {node.Path}"));
            }
            node.Children.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            return total;
        }

        top.Bytes = Walk(top);
        // Small files are only summed, so the map stays light on an old PC.
        big.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
        if (big.Count > 40) big.RemoveRange(40, big.Count - 40);
        return (top, big);
    }

    /// <summary>Sends a file or folder to the Recycle Bin (it can be restored from there).</summary>
    public static void ToRecycleBin(string path, bool isFolder)
    {
        if (isFolder)
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        else
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }
}
