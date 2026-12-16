using Microsoft.Win32;

namespace GameBooster.Services;

/// <summary>
/// Windows 11 puts new tray icons in the hidden "^" overflow, so the icon looks gone.
/// Windows keeps one key per tray icon under HKCU\Control Panel\NotifyIconSettings; IsPromoted=1
/// is the same switch as Settings > Personalization > Taskbar > Other system tray icons.
/// We turn it on once per exe location, so the user can still hide it later.
/// </summary>
public static class TrayPin
{
    private const string Root = @"Control Panel\NotifyIconSettings";

    /// <summary>True when our icon's entry was found (and promoted if needed).</summary>
    public static bool PromoteSelf()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return false;
        var found = false;
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Root);
            if (root is null) return false; // Windows 10: nothing to do
            foreach (var name in root.GetSubKeyNames())
            {
                using var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + name, writable: true);
                if (k?.GetValue("ExecutablePath") is not string path) continue;
                if (!string.Equals(path, exe, StringComparison.OrdinalIgnoreCase)) continue;
                found = true;
                if (k.GetValue("IsPromoted") is not int p || p != 1) k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
            }
        }
        catch { }
        return found;
    }
}
