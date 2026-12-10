namespace GameBooster.Core;

public sealed class ProcessClassifier
{
    private readonly HashSet<string> _whitelist;
    private readonly HashSet<string> _games;
    private readonly int _selfPid;
    private readonly string _windowsDir;

    public ProcessClassifier(
        IEnumerable<string> whitelist,
        IEnumerable<string> gameProcessNames,
        int selfPid,
        string windowsDir = @"C:\Windows")
    {
        _whitelist = new HashSet<string>(whitelist.Select(ProtectedProcesses.Normalize));
        _games = new HashSet<string>(gameProcessNames.Select(ProtectedProcesses.Normalize));
        _selfPid = selfPid;
        _windowsDir = windowsDir.TrimEnd('\\', '/') + "\\";
    }

    public ProcessCategory Classify(ProcInfo p)
    {
        var name = ProtectedProcesses.Normalize(p.Name);

        // PID 0/4 are Idle/System; session 0 holds services, which belong to Windows.
        if (p.Pid == _selfPid || p.Pid <= 4 || p.SessionId == 0)
            return ProcessCategory.Protected;
        if (ProtectedProcesses.Contains(name))
            return ProcessCategory.Protected;
        // Anything shipped inside the Windows folder is treated as part of Windows.
        if (p.Path is not null && p.Path.StartsWith(_windowsDir, StringComparison.OrdinalIgnoreCase))
            return ProcessCategory.Protected;
        if (_games.Contains(name))
            return ProcessCategory.Game;
        if (_whitelist.Contains(name))
            return ProcessCategory.Whitelisted;
        return p.HasWindow ? ProcessCategory.CanFreeze : ProcessCategory.SafeToFreeze;
    }

    public static string Label(ProcessCategory c) => c switch
    {
        ProcessCategory.Protected => L.P("Huwag galawin", "Never touch"),
        ProcessCategory.Whitelisted => "Whitelist",
        ProcessCategory.Game => L.P("Laro", "Game"),
        ProcessCategory.SafeToFreeze => L.P("Ligtas i-freeze", "Safe to freeze"),
        ProcessCategory.CanFreeze => L.P("Pwede i-freeze", "Can freeze"),
        _ => "",
    };

    public static bool IsFreezable(ProcessCategory c) =>
        c is ProcessCategory.SafeToFreeze or ProcessCategory.CanFreeze;
}
