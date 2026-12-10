using System.Windows;
using Forms = System.Windows.Forms;

namespace GameBooster.Services;

/// <summary>System tray icon with a quick menu, so the booster keeps running in the background.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public event Action? OpenRequested;
    /// <summary>Fill the menu just before it opens (current language and settings).</summary>
    public event Action<Forms.ContextMenuStrip>? BuildMenu;

    public TrayIcon()
    {
        _icon = new Forms.NotifyIcon
        {
            Text = "Game Booster",
            Icon = LoadIcon(),
            Visible = true,
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Game Booster"); // placeholder so the menu is allowed to open
        menu.Opening += (_, e) =>
        {
            menu.Items.Clear();
            BuildMenu?.Invoke(menu);
            e.Cancel = menu.Items.Count == 0;
        };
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
