using System.IO;
using System.Diagnostics;
using GameBooster.Core;

namespace GameBooster.Services;

public enum SessionState
{
    WaitingForGame,
    Running,
    Ended,
    GameNotFound,
}

/// <summary>
/// Launches a game and watches it. Call Tick() every few seconds.
/// Launchers often start the real game as another process, so we watch by name.
/// </summary>
public sealed class GameSession
{
    private readonly GameEntry _game;
    private readonly GamePriority _priority;
    private readonly HashSet<int> _prioritized = new();
    private readonly DateTime _startedAt = DateTime.UtcNow;
    private int _missingTicks;
    private bool _seen;

    public GameSession(GameEntry game, GamePriority priority)
    {
        _game = game;
        _priority = priority;
    }

    public SessionState State { get; private set; } = SessionState.WaitingForGame;
    public TimeSpan PlayTime { get; private set; }
    public string GameName => _game.Name;

    public bool Launch()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_game.ExePath, _game.Arguments ?? "")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(_game.ExePath) ?? "",
            })?.Dispose();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The game's folder. A process running from inside it counts as the game, so a stub .exe
    /// that starts "Game-Win64-Shipping.exe" is still tracked.
    /// </summary>
    private string GameDir
    {
        get
        {
            var dir = Path.GetDirectoryName(_game.ExePath) ?? "";
            var leaf = Path.GetFileName(dir).ToLowerInvariant();
            if (leaf is "bin" or "bin64" or "x64" or "win64" or "binaries")
                dir = Path.GetDirectoryName(dir) ?? dir;
            return dir.TrimEnd('\\') + "\\";
        }
    }

    private readonly Dictionary<int, bool> _isGame = new();

    private List<int> FindGamePids()
    {
        var gameDir = GameDir;
        var name = ProtectedProcesses.Normalize(_game.ProcessName);
        var pids = new List<int>();
        var alive = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                alive.Add(p.Id);
                if (!_isGame.TryGetValue(p.Id, out var isGame))
                {
                    isGame = ProtectedProcesses.Normalize(p.ProcessName) == name
                             || (Native.GetProcessPath(p.Id) is { } path
                                 && path.StartsWith(gameDir, StringComparison.OrdinalIgnoreCase));
                    _isGame[p.Id] = isGame;
                }
                if (isGame) pids.Add(p.Id);
            }
        }
        foreach (var pid in _isGame.Keys.Where(k => !alive.Contains(k)).ToList()) _isGame.Remove(pid);
        return pids;
    }

    public SessionState Tick()
    {
        if (State is SessionState.Ended or SessionState.GameNotFound) return State;

        var pids = FindGamePids();
        if (pids.Count > 0)
        {
            _seen = true;
            _missingTicks = 0;
            State = SessionState.Running;
            PlayTime = DateTime.UtcNow - _startedAt;
            var cls = _priority switch
            {
                GamePriority.High => ProcessPriorityClass.High,
                GamePriority.AboveNormal => ProcessPriorityClass.AboveNormal,
                _ => ProcessPriorityClass.Normal,
            };
            foreach (var pid in pids.Where(_prioritized.Add))
                ProcessControl.SetPriority(pid, cls);
        }
        else if (_seen)
        {
            // Two empty checks in a row so a quick restart of the game does not end the session.
            if (++_missingTicks >= 2) State = SessionState.Ended;
        }
        else if (DateTime.UtcNow - _startedAt > TimeSpan.FromSeconds(120))
        {
            State = SessionState.GameNotFound;
        }
        return State;
    }
}
