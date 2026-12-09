using System.Windows;
using Forms = System.Windows.Forms;

namespace GameBooster.Services;

/// <summary>System tray icon with a quick menu, so the booster keeps running in the background.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public event Action? OpenRequested;
    public event Action? TurboRequested;
    public event Action<Core.BoostProfile>? BoostRequested;
    public event Action? RestoreRequested;
    public event Action? ExitRequested;

    public TrayIcon()
    {
        _icon = new Forms.NotifyIcon
        {
            Text = "Game Booster",
            Icon = LoadIcon(),
            Visible = true,
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Buksan ang Game Booster", null, (_, _) => OpenRequested?.Invoke());
        menu.Items.Add("Turbo Panel (Ctrl+Shift+G)", null, (_, _) => TurboRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Boost: Medium", null, (_, _) => BoostRequested?.Invoke(Core.BoostProfile.Medium));
        menu.Items.Add("Boost: High", null, (_, _) => BoostRequested?.Invoke(Core.BoostProfile.High));
        menu.Items.Add("Restore lahat", null, (_, _) => RestoreRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke());
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) OpenRequested?.Invoke();
        };
    }

    public void ShowTip(string title, string text) =>
        _icon.ShowBalloonTip(3000, title, text, Forms.ToolTipIcon.Info);

    public void SetText(string text) => _icon.Text = text.Length > 63 ? text[..63] : text;

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/icon.ico"));
            if (res is not null)
                using (res.Stream)
                    return new System.Drawing.Icon(res.Stream, 32, 32);
        }
        catch { }
        return System.Drawing.SystemIcons.Application;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
