using System.IO;
using System.Windows;

namespace GameBooster.Services;

/// <summary>Original wallpapers made for Game Booster. Shipped inside the exe, copied out on first use.</summary>
public static class BuiltinWallpapers
{
    public static readonly (string File, string Name)[] All =
    {
        ("neon-storm.jpg", "Neon Storm"),
        ("turbine-core.jpg", "Turbine Core"),
        ("circuit-horizon.jpg", "Circuit Horizon"),
        ("nebula-drift.jpg", "Nebula Drift"),
    };

    public static string PathFor(string file) => Path.Combine(App.DataDir, "wallpapers", "builtin-" + file);

    /// <summary>Copies the picture out of the exe (once) and returns its path on disk.</summary>
    public static string? Extract(string file)
    {
        var dest = PathFor(file);
        if (File.Exists(dest)) return dest;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var res = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/Wallpapers/{file}"));
            if (res is null) return null;
            using (res.Stream)
            using (var f = File.Create(dest))
                res.Stream.CopyTo(f);
            return dest;
        }
        catch
        {
            return null;
        }
    }
}
