using System.IO;
using System.Diagnostics;
using GameBooster.Core;

namespace GameBooster.Services;

public sealed record BoostResult(
    BoostProfile Profile,
    long FreedBytes,
    int Trimmed,
    int Frozen,
    bool StandbyPurged,
    bool PowerSwitched,
    int ServicesPaused,
    IReadOnlyList<string> Notes);

/// <summary>
/// Applies a profile and undoes it. Everything it changes is written to frozen.json
/// before it is changed, so Restore works even after a crash or a power cut.
/// </summary>
public sealed class BoostEngine
{
    private readonly string _statePath;
    private readonly SystemMonitor _monitor;
    private FrozenState _state;

    public BoostEngine(string dataDir, SystemMonitor monitor)
    {
        _statePath = Path.Combine(dataDir, "frozen.json");
        _monitor = monitor;
        _state = JsonStore.Load<FrozenState>(_statePath);
    }

    public bool HasSomethingToRestore => !_state.IsEmpty;
    public IReadOnlyCollection<int> FrozenPids => _state.Processes.Select(p => p.Pid).ToHashSet();

    public ProcessClassifier MakeClassifier(AppSettings settings, string? extraGame = null)
    {
        var games = settings.Games.Select(g => g.ProcessName).ToList();
        if (extraGame is not null) games.Add(extraGame);
        return new ProcessClassifier(settings.Whitelist, games, Environment.ProcessId,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }

    public BoostResult Boost(BoostProfile profile, AppSettings settings, string? gameProcessName, string? gameFolder = null)
    {
        var plan = BoostPlan.For(profile);
        var notes = new List<string>();
        var isAdmin = Admin.IsAdmin();
        var before = SystemMonitor.GetMemory().AvailableBytes;
        var procs = _monitor.GetProcesses();
        var classifier = MakeClassifier(settings, gameProcessName);

        // 1. Freeze (High). Save first, then suspend.
        int frozen = 0;
        var targets = plan.FreezeTargets(procs, classifier)
            .Where(p => _state.Processes.All(f => f.Pid != p.Pid))
            .ToList();
        if (targets.Count > 0)
        {
            _state.Processes.AddRange(targets.Select(t => new FrozenProc(t.Pid, t.Name)));
            Save();
            foreach (var t in targets)
            {
                if (ProcessControl.Suspend(t.Pid)) frozen++;
                else _state.Processes.RemoveAll(f => f.Pid == t.Pid);
            }
            Save();
        }

        // 2. Trim RAM of background apps (frozen ones included).
        int trimmed = BoostPlan.TrimTargets(procs, classifier).Count(p => ProcessControl.TrimMemory(p.Pid));

        // 3. Standby list (admin only).
        bool purged = false;
        if (plan.PurgeStandbyList)
        {
            purged = isAdmin && MemoryCleaner.PurgeStandbyList();
            if (!isAdmin) notes.Add(L.P("Hindi nalinis ang standby RAM: kailangan ng admin.", "Standby RAM not cleared: needs admin."));
        }

        // 4. Power plan.
        bool powerSwitched = false;
        if (plan.HighPerformancePower && _state.PreviousPowerPlan is null)
        {
            var previous = PowerPlan.SwitchToHighPerformance();
            if (previous is not null)
            {
                _state.PreviousPowerPlan = previous;
                Save();
                powerSwitched = true;
            }
        }

        // 5. Background services (admin only).
        int paused = 0;
        if (plan.PauseBackgroundServices)
        {
            if (!isAdmin) notes.Add(L.P("Hindi na-pause ang Windows Update at Search: kailangan ng admin.", "Windows Update and Search not paused: needs admin."));
            else
            {
                foreach (var svc in BoostPlan.ServicesToPause)
                {
                    if (_state.StoppedServices.Contains(svc)) continue;
                    _state.StoppedServices.Add(svc);
                    Save();
                    if (BackgroundServices.Stop(svc)) paused++;
                    else _state.StoppedServices.Remove(svc);
                }
                Save();
            }
        }

        // 6. Windows Security and scheduled maintenance: gentle while gaming (admin only).
        if (settings.SecurityGameMode)
        {
            if (!isAdmin) notes.Add(L.P("Hindi naayos ang Windows Security para sa laro: kailangan ng admin.", "Windows Security not tuned for gaming: needs admin."));
            else notes.AddRange(TuneSecurity(settings, gameFolder));
        }

        Thread.Sleep(600);
        var freed = Math.Max(0, SystemMonitor.GetMemory().AvailableBytes - before);
        return new BoostResult(profile, freed, trimmed, frozen, purged, powerSwitched, paused, notes);
    }

    private IEnumerable<string> TuneSecurity(AppSettings settings, string? gameFolder)
    {
        var notes = new List<string>();
        // Defender scans: low CPU and low priority. Real-time protection stays on.
        if (_state.DefenderCpuLoad is null && SecurityTweaks.GetDefenderScan() is { } now
            && (now.cpu > BoostPlan.DefenderScanCpuDuringBoost || !now.low))
        {
            _state.DefenderCpuLoad = now.cpu;
            _state.DefenderLowCpuPriority = now.low;
            Save();
            if (SecurityTweaks.SetDefenderScan(BoostPlan.DefenderScanCpuDuringBoost, true))
                notes.Add(L.P($"Windows Security: {BoostPlan.DefenderScanCpuDuringBoost}% CPU lang ang scans (dating {now.cpu}%).", $"Windows Security: scans limited to {BoostPlan.DefenderScanCpuDuringBoost}% CPU (was {now.cpu}%)."));
            else { _state.DefenderCpuLoad = null; _state.DefenderLowCpuPriority = null; Save(); }
        }
        // Scheduled scans and maintenance wait until after the game.
        int tasks = 0;
        foreach (var t in BoostPlan.TasksToPause)
        {
            if (_state.DisabledTasks.Contains(t) || !SecurityTweaks.TaskEnabled(t)) continue;
            _state.DisabledTasks.Add(t);
            Save();
            if (SecurityTweaks.SetTask(t, false)) tasks++;
            else { _state.DisabledTasks.Remove(t); Save(); }
        }
        if (tasks > 0) notes.Add(L.P($"Pinahinto muna ang {tasks} scheduled scan at maintenance.", $"Paused {tasks} scheduled scans and maintenance jobs."));
        // Optional: Defender skips the game folder while playing.
        if (settings.ExcludeGameFolder && gameFolder is not null && !_state.DefenderExclusions.Contains(gameFolder, StringComparer.OrdinalIgnoreCase)
            && !SecurityTweaks.IsExcluded(gameFolder))
        {
            _state.DefenderExclusions.Add(gameFolder);
            Save();
            if (SecurityTweaks.AddExclusion(gameFolder)) notes.Add(L.P($"Hindi muna sini-scan ang {gameFolder} habang naglalaro.", $"{gameFolder} isn't scanned while you play."));
            else { _state.DefenderExclusions.Remove(gameFolder); Save(); }
        }
        return notes;
    }

    /// <summary>
    /// Light clean-up for Auto Boost: trims the RAM of background apps and clears standby RAM (admin).
    /// Nothing is frozen or closed, so it is safe to run on its own.
    /// </summary>
    public BoostResult Refresh(AppSettings settings, string? gameProcessName)
    {
        var before = SystemMonitor.GetMemory().AvailableBytes;
        var procs = _monitor.GetProcesses();
        var classifier = MakeClassifier(settings, gameProcessName);
        int trimmed = BoostPlan.TrimTargets(procs, classifier).Count(p => ProcessControl.TrimMemory(p.Pid));
        var purged = Admin.IsAdmin() && MemoryCleaner.PurgeStandbyList();
        Thread.Sleep(500);
        var freed = Math.Max(0, SystemMonitor.GetMemory().AvailableBytes - before);
        return new BoostResult(BoostProfile.Medium, freed, trimmed, 0, purged, false, 0, Array.Empty<string>());
    }

    /// <summary>Raises the game's priority. Returns how many game processes were set.</summary>
    public static int ApplyGamePriority(string gameProcessName, GamePriority priority)
    {
        var cls = priority switch
        {
            GamePriority.High => ProcessPriorityClass.High,
            GamePriority.AboveNormal => ProcessPriorityClass.AboveNormal,
            _ => ProcessPriorityClass.Normal,
        };
        int n = 0;
        foreach (var p in Process.GetProcessesByName(gameProcessName))
            using (p)
                if (ProcessControl.SetPriority(p.Id, cls)) n++;
        return n;
    }

    /// <summary>Manually freeze one app from the Analyzer list.</summary>
    public bool FreezeOne(ProcInfo p, ProcessClassifier classifier)
    {
        if (!ProcessClassifier.IsFreezable(classifier.Classify(p))) return false;
        if (_state.Processes.Any(f => f.Pid == p.Pid)) return true;
        _state.Processes.Add(new FrozenProc(p.Pid, p.Name));
        Save();
        if (ProcessControl.Suspend(p.Pid))
        {
            ProcessControl.TrimMemory(p.Pid);
            return true;
        }
        _state.Processes.RemoveAll(f => f.Pid == p.Pid);
        Save();
        return false;
    }

    public void ResumeOne(int pid)
    {
        ProcessControl.Resume(pid);
        _state.Processes.RemoveAll(f => f.Pid == pid);
        Save();
    }

    /// <summary>Undo everything: unfreeze apps, old power plan, restart services.</summary>
    public int Restore()
    {
        int resumed = 0;
        foreach (var f in _state.Processes)
        {
            try
            {
                using var p = Process.GetProcessById(f.Pid);
                // Only resume the same program: a PID can be reused after a reboot.
                if (ProtectedProcesses.Normalize(p.ProcessName) == ProtectedProcesses.Normalize(f.Name)
                    && ProcessControl.Resume(f.Pid))
                    resumed++;
            }
            catch (ArgumentException)
            {
                // Already closed.
            }
        }

        if (_state.PreviousPowerPlan is { } plan) PowerPlan.SetActive(plan);
        foreach (var svc in _state.StoppedServices) BackgroundServices.Start(svc);
        if (_state.DefenderCpuLoad is int cpu) SecurityTweaks.SetDefenderScan(cpu, _state.DefenderLowCpuPriority ?? false);
        foreach (var t in _state.DisabledTasks) SecurityTweaks.SetTask(t, true);
        foreach (var f in _state.DefenderExclusions) SecurityTweaks.RemoveExclusion(f);

        _state = new FrozenState();
        Save();
        return resumed;
    }

    private void Save()
    {
        try { JsonStore.Save(_statePath, _state); }
        catch { /* disk full or locked: keep going, state stays in memory */ }
    }
}
