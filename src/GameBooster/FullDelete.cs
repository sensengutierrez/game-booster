using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GameBooster.Core;
using GameBooster.Services;

namespace GameBooster;

/// <summary>
/// Full delete: 1) run the app's own uninstaller (Steam games through Steam), 2) find what it left
/// behind (install folder, AppData, ProgramData, My Games, a moved copy on another drive), 3) delete
/// what the user ticks, to the Recycle Bin unless they choose permanent. Saves start unticked.
/// </summary>
public sealed class FullDeleteWindow : Window
{
    private readonly InstalledApp _app;
    private readonly StackPanel _list = new();
    private readonly TextBlock _status;
    private readonly CheckBox _permanent;
    private readonly Button _delete, _find;
    private readonly Dictionary<CheckBox, (string path, long bytes)> _checks = new();

    public bool Deleted { get; private set; }

    public FullDeleteWindow(Window owner, InstalledApp app)
    {
        _app = app;
        Owner = owner.IsVisible ? owner : null;
        Topmost = Owner is null;
        Title = L.P($"Full delete: {app.Name}", $"Full delete: {app.Name}");
        Width = 620; Height = 640; MinWidth = 480; MinHeight = 460;
        WindowStartupLocation = Owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Bg");
        Icon = owner.Icon;

        var root = new DockPanel { Margin = new Thickness(16) };
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(new TextBlock { Text = app.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        top.Children.Add(new TextBlock { Text = app.Folder ?? app.Exe ?? "", TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 10) }.WithMuted());

        // Step 1
        var hasUninstaller = app.Uninstall is not null || app.SteamAppId is not null;
        top.Children.Add(new TextBlock { Text = L.P("1. I-uninstall", "1. Uninstall"), FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock
        {
            Text = hasUninstaller
                ? app.SteamAppId is not null
                    ? L.P("Bubuksan ang Steam para i-uninstall ang laro. Pindutin ang Uninstall doon.", "Steam opens to uninstall the game. Press Uninstall there.")
                    : L.P("Patatakbuhin ang sariling uninstaller ng app. Sundan ang mga hakbang nito.", "The app's own uninstaller runs. Follow its steps.")
                : L.P("Walang uninstaller ang app na ito. Diretso na sa hakbang 2.", "This app has no uninstaller. Go straight to step 2."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6),
        }.WithMuted());
        var run = new Button { Style = (Style)FindResource("Btn"), Content = L.P("Patakbuhin ang uninstaller", "Run the uninstaller"), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = hasUninstaller };
        run.Click += async (_, _) => await RunUninstaller(run);
        top.Children.Add(run);

        // Step 2
        top.Children.Add(new TextBlock { Text = L.P("2. Burahin ang natira", "2. Delete what's left"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 0) });
        top.Children.Add(new TextBlock
        {
            Text = L.P("Hinahanap ang folder ng app at mga naiwan nito sa AppData, ProgramData at Documents. Ang saves ng laro ay hindi naka-check.",
                       "Finds the app's folder and what it left in AppData, ProgramData and Documents. Game saves start unticked."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6),
        }.WithMuted());
        _find = new Button { Style = (Style)FindResource("Btn"), Content = L.P("Hanapin ang natira", "Find leftovers"), HorizontalAlignment = HorizontalAlignment.Left };
        _find.Click += async (_, _) => await FindLeftovers();
        top.Children.Add(_find);
        root.Children.Add(top);

        var bottom = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        _permanent = new CheckBox { Content = L.P("Tuluyang burahin para lumuwag agad ang space (hindi dadaan sa Recycle Bin)", "Delete permanently to free space now (skip the Recycle Bin)") };
        bottom.Children.Add(_permanent);
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) }.WithMuted();
        bottom.Children.Add(_status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _delete = new Button { Style = (Style)FindResource("Btn"), Content = L.P("Burahin ang napili", "Delete selected"), IsEnabled = false };
        _delete.Click += async (_, _) => await DeleteSelected();
        var close = new Button { Style = (Style)FindResource("Btn"), Content = L.P("Isara", "Close"), Margin = new Thickness(0), IsCancel = true };
        buttons.Children.Add(_delete);
        buttons.Children.Add(close);
        bottom.Children.Add(buttons);
        root.Children.Add(bottom);

        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0) });
        Content = root;
        if (!hasUninstaller) Loaded += async (_, _) => await FindLeftovers();
    }

    // ---------- step 1 ----------

    private async Task RunUninstaller(Button run)
    {
        run.IsEnabled = false;
        try
        {
            if (_app.SteamAppId is not null)
            {
                Process.Start(new ProcessStartInfo($"steam://uninstall/{_app.SteamAppId}") { UseShellExecute = true })?.Dispose();
                _status.Text = L.P("Bukas na ang Steam. Kapag tapos na ang uninstall doon, pindutin ang Hanapin ang natira.", "Steam is open. When the uninstall there is done, press Find leftovers.");
                return;
            }
            var (exe, args) = SplitCommand(_app.Uninstall!);
            _status.Text = L.P("Tumatakbo ang uninstaller...", "Uninstaller running...");
            using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
            if (p is not null) await p.WaitForExitAsync();
            _status.Text = L.P("Tapos na ang uninstaller (o naghihintay pa ng sagot mo sa window nito). Kapag tapos na, pindutin ang Hanapin ang natira.",
                               "The uninstaller finished (or still waits for you in its window). When it's done, press Find leftovers.");
            AppPicker.Forget();
        }
        catch (Exception ex)
        {
            _status.Text = L.P("Hindi napatakbo ang uninstaller: ", "Couldn't run the uninstaller: ") + ex.Message;
        }
        finally { run.IsEnabled = true; }
    }

    /// <summary>Splits an UninstallString like "\"C:\\x\\unins000.exe\" /SILENT" or "MsiExec.exe /X{GUID}".</summary>
    private static (string exe, string args) SplitCommand(string cmd)
    {
        cmd = cmd.Trim();
        if (cmd.StartsWith('"'))
        {
            var end = cmd.IndexOf('"', 1);
            if (end > 0) return (cmd[1..end], cmd[(end + 1)..].Trim());
        }
        var i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? (cmd[..(i + 4)], cmd[(i + 4)..].Trim()) : (cmd, "");
    }

    // ---------- step 2 ----------

    private async Task FindLeftovers()
    {
        _find.IsEnabled = false;
        _list.Children.Clear();
        _checks.Clear();
        _status.Text = L.P("Hinahanap...", "Searching...");
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var found = await Task.Run(() =>
        {
            var items = new List<(string path, string kind, bool save, long bytes)>();
            void Try(string path, string kind, bool save)
            {
                if (!Directory.Exists(path) || items.Any(i => string.Equals(i.path, path, StringComparison.OrdinalIgnoreCase))) return;
                if (MoveRules.WhyNot(path, win, user) is not null) return; // never system or profile roots
                var bytes = AppMover.IsLink(path) ? 0 : AppMover.Measure(path).bytes;
                items.Add((path, kind, save, bytes));
            }

            if (_app.Folder is not null)
            {
                Try(_app.Folder, L.P("Folder ng app", "App folder"), false);
                // Moved to another drive with Game Booster? Its real files are there.
                var moved = AppMover.Load().Items.FirstOrDefault(m => string.Equals(m.Original, _app.Folder, StringComparison.OrdinalIgnoreCase));
                if (moved is not null && Directory.Exists(moved.Target))
                    items.Add((moved.Target, L.P("Nailipat na kopya", "Moved copy"), false, AppMover.Measure(moved.Target).bytes));
            }
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var c in Leftovers.Candidates(_app.Name, _app.Folder is null ? null : Path.GetFileName(_app.Folder.TrimEnd('\\')), _app.Publisher,
                         Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), local,
                         Path.Combine(Path.GetDirectoryName(local)!, "LocalLow"),
                         Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), docs, Path.Combine(user, "Saved Games")))
                Try(c.Path, c.Kind, c.IsSave);
            return items;
        });

        foreach (var (path, kind, save, bytes) in found)
        {
            var cb = new CheckBox
            {
                IsChecked = !save, Margin = new Thickness(0, 6, 0, 0),
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = $"{path}  ·  {AppMover.Gb(bytes)}", FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = save ? kind + L.P("  ·  Maaaring saves o settings mo. I-check lang kung sigurado.", "  ·  May hold your saves or settings. Tick only if sure.") : kind, FontSize = 12 }.WithMuted(),
                    },
                },
            };
            cb.Checked += (_, _) => UpdateTotal();
            cb.Unchecked += (_, _) => UpdateTotal();
            _checks[cb] = (path, bytes);
            _list.Children.Add(cb);
        }
        if (found.Count == 0)
            _list.Children.Add(new TextBlock { Text = L.P("Walang natira. Malinis na.", "Nothing left. All clean.") }.WithMuted());
        UpdateTotal();
        _find.IsEnabled = true;
    }

    private void UpdateTotal()
    {
        var sel = _checks.Where(kv => kv.Key.IsChecked == true).ToList();
        _delete.IsEnabled = sel.Count > 0;
        _status.Text = sel.Count == 0 ? "" : L.P($"Napili: {sel.Count}, {AppMover.Gb(sel.Sum(s => s.Value.bytes))}", $"Selected: {sel.Count}, {AppMover.Gb(sel.Sum(s => s.Value.bytes))}");
    }

    private async Task DeleteSelected()
    {
        var sel = _checks.Where(kv => kv.Key.IsChecked == true).Select(kv => kv.Value).ToList();
        if (sel.Count == 0) return;
        var running = AppMover.RunningInside(sel.Select(s => s.path).ToArray());
        if (running.Count > 0)
        {
            _status.Text = L.P($"Bukas pa ang: {string.Join(", ", running)}. Isara muna.", $"Still running: {string.Join(", ", running)}. Close it first.");
            return;
        }
        var permanent = _permanent.IsChecked == true;
        var isGame = _app.SteamAppId is not null || App.Settings.Games.Any(g => _app.Folder is not null && MoveRules.IsInside(g.ExePath, _app.Folder));
        var list = string.Join("\n", sel.Select(s => "• " + s.path));
        var msg = L.P($"Buburahin ang:\n{list}\n\n", $"Delete:\n{list}\n\n")
                  + (isGame ? L.P($"LARO ITO ({_app.Name}). Kapag binura, kailangan itong i-download ulit.\n\n", $"THIS IS A GAME ({_app.Name}). After deleting you'd have to download it again.\n\n") : "")
                  + (permanent ? L.P("Tuluyan itong mabubura at HINDI na maibabalik.", "It will be gone for good and CAN'T be brought back.")
                               : L.P("Mapupunta ito sa Recycle Bin.", "It goes to the Recycle Bin."));
        if (MessageBox.Show(this, msg, "Game Booster", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        _delete.IsEnabled = _find.IsEnabled = false;
        _status.Text = L.P("Binubura...", "Deleting...");
        var errors = new List<string>();
        long freed = 0;
        await Task.Run(() =>
        {
            foreach (var (path, bytes) in sel)
            {
                try
                {
                    if (AppMover.IsLink(path)) Directory.Delete(path); // only the link, never through it
                    else if (permanent) DeleteForever(path);
                    else DiskScanner.ToRecycleBin(path, true);
                    freed += bytes;
                }
                catch (Exception ex) { errors.Add(ErrorText.Explain(ex, path)); }
            }
        });

        // Forget the app everywhere it was listed.
        var gone = sel.Where(s => !Directory.Exists(s.path)).Select(s => s.path).ToList();
        App.Settings.Games.RemoveAll(g => gone.Any(p => MoveRules.IsInside(g.ExePath, p)));
        App.Settings.QuickApps.RemoveAll(a => gone.Any(p => MoveRules.IsInside(a.Path, p)));
        App.SaveSettings();
        AppMover.Forget(gone);
        AppPicker.Forget();
        Deleted = true;

        _status.Text = errors.Count == 0
            ? L.P($"Tapos! {AppMover.Gb(freed)} ang nabura.", $"Done! Deleted {AppMover.Gb(freed)}.")
            : L.P("May hindi nabura (baka kailangan ng Run as Admin):\n", "Some couldn't be deleted (may need Run as Admin):\n") + string.Join("\n", errors.Take(4));
        await FindLeftovers();
    }

    /// <summary>Deletes a folder for good. Links inside are removed as links; what they point to is left alone.</summary>
    private static void DeleteForever(string folder)
    {
        foreach (var e in new DirectoryInfo(folder).GetFileSystemInfos())
        {
            if (e.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                if (e is DirectoryInfo) Directory.Delete(e.FullName); else File.Delete(e.FullName);
            }
            else if (e is DirectoryInfo d) DeleteForever(d.FullName);
            else { e.Attributes = FileAttributes.Normal; e.Delete(); }
        }
        new DirectoryInfo(folder).Attributes = FileAttributes.Directory;
        Directory.Delete(folder, false);
    }
}
