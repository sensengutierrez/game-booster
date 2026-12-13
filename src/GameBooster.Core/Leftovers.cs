using System.Text.RegularExpressions;

namespace GameBooster.Core;

/// <summary>A folder an app may leave behind after it is uninstalled.</summary>
public sealed record LeftoverCandidate(string Path, string Kind, bool IsSave);

/// <summary>
/// Where apps leave files after uninstalling. Only folders whose name is exactly the app's name
/// (or its install folder's name) are suggested, so nothing unrelated is ever offered for delete.
/// </summary>
public static class Leftovers
{
    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "google", "temp", "tmp", "packages", "programs", "common", "cache", "data", "app", "apps",
        "games", "game", "my games", "steam", "intel", "nvidia", "amd", "adobe", "apple", "mozilla", "default", "user",
        "users", "public", "documents", "downloads", "desktop", "pictures", "videos", "music", "system", "local", "roaming",
        "locallow", "programdata", "program files", "launcher", "client", "unity", "unreal", "epic games", "gamebooster",
    };

    /// <summary>The names a leftover folder may have.</summary>
    public static List<string> Names(string appName, string? installFolderName)
    {
        var list = new List<string>();
        void Add(string? n)
        {
            n = n?.Trim();
            if (string.IsNullOrEmpty(n) || n.Length < 3 || Generic.Contains(n)) return;
            if (!list.Contains(n, StringComparer.OrdinalIgnoreCase)) list.Add(n);
        }
        Add(appName);
        Add(Regex.Replace(appName, "\\s+", ""));
        // "MIR4 (Steam)" or "Foo 2.1.0" -> "MIR4", "Foo"
        Add(Regex.Replace(appName, "\\s*(\\(.*\\)|v?\\d+(\\.\\d+)+.*)$", ""));
        Add(installFolderName);
        return list;
    }

    private static string J(string a, string b) => a.TrimEnd('\\') + "\\" + b;

    /// <summary>All places to look (they may not exist). Save folders are marked so they start unticked.</summary>
    public static List<LeftoverCandidate> Candidates(string appName, string? installFolderName, string? publisher,
        string roaming, string local, string localLow, string programData, string documents, string savedGames)
    {
        var names = Names(appName, installFolderName);
        var pubs = new List<string?> { null };
        var pub = publisher?.Trim();
        if (!string.IsNullOrEmpty(pub) && pub.Length >= 3 && !Generic.Contains(pub)) pubs.Add(Regex.Replace(pub, "(,?\\s+(inc|ltd|llc|co|corp|corporation)\\.?)$", "", RegexOptions.IgnoreCase));

        var roots = new (string root, string kind, bool save)[]
        {
            (roaming, "AppData\\Roaming", false), (local, "AppData\\Local", false), (localLow, "AppData\\LocalLow", false),
            (programData, "ProgramData", false),
            (J(documents, "My Games"), "Documents\\My Games", true), (documents, "Documents", true),
            (savedGames, "Saved Games", true),
        };
        var result = new List<LeftoverCandidate>();
        foreach (var (root, kind, save) in roots)
            foreach (var p in pubs)
                foreach (var n in names)
                {
                    var path = p is null ? J(root, n) : J(J(root, p), n);
                    if (!result.Any(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)))
                        result.Add(new LeftoverCandidate(path, kind, save));
                }
        return result;
    }
}
