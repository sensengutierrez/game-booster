using System.Windows;
using System.Windows.Media;

namespace GameBooster.Services;

public static class ThemeManager
{
    /// <summary>Swaps the theme brushes. With a wallpaper the panels turn see-through.</summary>
    public static void Apply(bool dark, bool hasWallpaper, int panelOpacityPercent = 72)
    {
        byte a = hasWallpaper ? (byte)Math.Round(Math.Clamp(panelOpacityPercent, 40, 100) * 2.55) : (byte)0xFF;
        if (dark)
        {
            Set("Bg", 0x0D1117, 0xFF);
            Set("Panel", 0x161B22, a);
            Set("PanelHi", 0x1F2630, a);
            Set("PanelAlt", 0x1A2028, a);
            Set("Select", 0x24384A, 0xFF);
            Set("Line", 0x2D3540, 0xFF);
            Set("Text", 0xE6EDF3, 0xFF);
            Set("Muted", 0x9AA4AE, 0xFF);
            Set("Cyan", 0x00E5FF, 0xFF);
            Set("Popup", 0x1B222B, 0xFF);
        }
        else
        {
            Set("Bg", 0xF3F5F8, 0xFF);
            Set("Panel", 0xFFFFFF, a);
            Set("PanelHi", 0xE9EDF2, a);
            Set("PanelAlt", 0xF5F7FA, a);
            Set("Select", 0xCDEFF5, 0xFF);
            Set("Line", 0xCBD3DC, 0xFF);
            Set("Text", 0x121820, 0xFF);
            Set("Muted", 0x56606C, 0xFF);
            Set("Cyan", 0x0091AD, 0xFF);
            Set("Popup", 0xFFFFFF, 0xFF);
        }
    }

    private static void Set(string key, int rgb, byte alpha)
    {
        var c = Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        var b = new SolidColorBrush(c);
        b.Freeze();
        Application.Current.Resources[key] = b;
    }
}
