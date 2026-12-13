using System.IO;
using System.Windows;
using System.Windows.Threading;
using GameBooster.Core;
using GameBooster.Services;

namespace GameBooster;

public partial class App : Application
{
    public static string DataDir { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameBooster");

    public static string SettingsPath => System.IO.Path.Combine(DataDir, "settings.json");

    public static SystemMonitor Monitor { get; private set; } = null!;
    public static BoostEngine Engine { get; private set; } = null!;
    public static AppSettings Settings { get; private set; } = null!;

    /// <summary>Set before a real exit so the window doesn't hide to the tray instead.</summary>
    public static bool ShuttingDown { get; set; }

    private static Mutex? _single;
    private static bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // One copy at a time, so two boosters never fight over the same apps.
        _single = new Mutex(true, "GameBooster.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show(L.P("Bukas na ang Game Booster. Tingnan ang icon nito sa tray, malapit sa orasan.", "Game Booster is already open. Look for its icon in the tray, near the clock."), "Game Booster");
            Shutdown();
            return;
        }

        Updater.CleanupOld();
        Directory.CreateDirectory(DataDir);
        Settings = JsonStore.Load<AppSettings>(SettingsPath);
        if (!Settings.EnglishDefaultApplied)
        {
            Settings.Language = "en";
            Settings.EnglishDefaultApplied = true;
            JsonStore.Save(SettingsPath, Settings);
        }
        L.En = Settings.Language == "en";
        Monitor = new SystemMonitor();
        Engine = new BoostEngine(DataDir, Monitor);

        // Last time the app closed while apps were frozen (crash, power cut): undo it now.
        if (Engine.HasSomethingToRestore)
        {
            var n = Engine.Restore();
            MessageBox.Show(L.P($"Na-restore ang {n} app na naiwang naka-freeze noong huling session.", $"Restored {n} apps left frozen from the last session."), "Game Booster");
        }

        DispatcherUnhandledException += OnCrash;
        AppDomain.CurrentDomain.UnhandledException += (_, _) => SafeRestore();

        // First run with wallpapers: start with our own built-in set.
        if (!Settings.WallpaperDefaultsApplied)
        {
            if (Settings.Wallpapers.Count == 0)
                foreach (var w in BuiltinWallpapers.All)
                    if (BuiltinWallpapers.Extract(w.File) is { } path) Settings.Wallpapers.Add(path);
            Settings.WallpaperDefaultsApplied = true;
            SaveSettings();
        }

        base.OnStartup(e);
        ThemeManager.Apply(Settings.DarkMode, Settings.Wallpapers.Count > 0, Settings.PanelOpacity);
        if (Settings.StartWithWindows) Services.Startup.Set(true); // keep the path right if the exe moved
        var main = new MainWindow();
        MainWindow = main;
        if (e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase))
            new System.Windows.Interop.WindowInteropHelper(main).EnsureHandle(); // runs in the tray, hotkey works
        else
            main.Show();
    }

    private void OnCrash(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        SafeRestore();
        MessageBox.Show(L.P("May error: ", "Error: ") + e.Exception.Message + L.P("\nNa-restore na ang lahat ng apps.", "\nAll apps were restored."), "Game Booster");
        e.Handled = true;
    }

    public static void SaveSettings()
    {
        if (Settings is null) return;
        try { JsonStore.Save(SettingsPath, Settings); } catch { }
    }

    /// <summary>Restart with admin rights (UAC). Hands the single-instance lock to the new copy.</summary>
    public static void RestartElevated() => HandOffAndStart(Environment.ProcessPath!, elevated: true);

    /// <summary>
    /// Restores everything, releases the single-instance lock, starts the given exe and exits.
    /// If the start is refused (UAC "No"), keeps running.
    /// </summary>
    public static bool HandOffAndStart(string exe, bool elevated = false)
    {
        SafeRestore();
        if (_ownsMutex) { _single?.ReleaseMutex(); _ownsMutex = false; }
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true };
            if (elevated) psi.Verb = "runas";
            System.Diagnostics.Process.Start(psi);
            ShuttingDown = true;
            Current.Shutdown();
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            _single = new Mutex(true, "GameBooster.SingleInstance", out _ownsMutex);
            return false;
        }
    }

    private static void SafeRestore()
    {
        try { Engine?.Restore(); } catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Never leave apps frozen after the booster closes.
        SafeRestore();
        SaveSettings();
        if (_ownsMutex) _single?.ReleaseMutex();
        base.OnExit(e);
    }
}
