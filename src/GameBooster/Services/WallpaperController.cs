using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;

namespace GameBooster.Services;

/// <summary>
/// Slideshow of the user's own pictures (crossfade + slow zoom) and the electric bolts behind the UI.
/// Kept cheap for old laptops: pictures are decoded at 1280 px, at most 2 bolts at a time,
/// and everything stops while a game is running or the window is minimized.
/// </summary>
public sealed class WallpaperController
{
    private readonly Image _a, _b;
    private readonly FrameworkElement _dim;
    private readonly Canvas _electric;
    private readonly DispatcherTimer _slide = new();
    private readonly DispatcherTimer _zap = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly Random _rng = new();
    private List<string> _files = new();
    private int _index = -1;
    private bool _frontIsA;
    private bool _animations, _electricOn, _paused;
    private Color _boltColor = Color.FromRgb(0x00, 0xE5, 0xFF);

    public WallpaperController(Image a, Image b, FrameworkElement dim, Canvas electric)
    {
        _a = a; _b = b; _dim = dim; _electric = electric;
        _slide.Tick += (_, _) => NextPicture();
        _zap.Tick += (_, _) => MaybeZap();
    }

    public bool HasPictures => _files.Count > 0;

    public void Configure(IEnumerable<string> files, int seconds, bool animations, bool electric)
    {
        _files = files.Where(File.Exists).ToList();
        _animations = animations;
        _electricOn = electric && animations;
        _slide.Interval = TimeSpan.FromSeconds(Math.Clamp(seconds, 5, 120));
        _dim.Visibility = HasPictures ? Visibility.Visible : Visibility.Collapsed;
        if (!HasPictures)
        {
            _a.Source = _b.Source = null;
            _a.Opacity = _b.Opacity = 0;
        }
        _index = -1;
        Restart();
    }

    public void SetBoltColor(Color c) => _boltColor = c;

    /// <summary>Shows the next picture now and restarts the timer.</summary>
    public void Next()
    {
        if (!HasPictures || _paused) return;
        _slide.Stop();
        NextPicture();
        _slide.Start();
    }

    public void Pause()
    {
        _paused = true;
        _slide.Stop();
        _zap.Stop();
        _electric.Children.Clear();
        StopZoom(_a);
        StopZoom(_b);
    }

    public void Resume()
    {
        if (!_paused) return;
        _paused = false;
        Restart();
    }

    private void Restart()
    {
        _slide.Stop();
        _zap.Stop();
        if (_paused) return;
        if (HasPictures)
        {
            NextPicture();
            if (_files.Count > 1 || _animations) _slide.Start();
        }
        if (_electricOn) _zap.Start();
        else _electric.Children.Clear();
    }

    private void NextPicture()
    {
        if (_files.Count == 0) return;
        _index = (_index + 1) % _files.Count;
        var bmp = Load(_files[_index]);
        if (bmp is null) return;

        var front = _frontIsA ? _b : _a;   // the one coming in
        var back = _frontIsA ? _a : _b;
        _frontIsA = !_frontIsA;
        front.Source = bmp;

        var fade = TimeSpan.FromMilliseconds(_animations ? 1400 : 0);
        front.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, fade));
        back.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, fade));

        if (_animations && front.RenderTransform is ScaleTransform st)
        {
            var zoom = new DoubleAnimation(1.0, 1.08, _slide.Interval + TimeSpan.FromSeconds(2));
            st.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
        }
    }

    private static void StopZoom(Image img)
    {
        if (img.RenderTransform is ScaleTransform st)
        {
            st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }
    }

    private static BitmapImage? Load(string path)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri(path);
            b.DecodePixelWidth = 1280;
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch
        {
            return null;
        }
    }

    // ---------- electric bolts ----------

    private void MaybeZap()
    {
        if (_electric.Children.Count >= 4 || _rng.NextDouble() > 0.12) return;
        double w = _electric.ActualWidth, h = _electric.ActualHeight;
        if (w < 50 || h < 50) return;

        // Start on a random edge, run inward.
        Point start = _rng.Next(4) switch
        {
            0 => new Point(_rng.NextDouble() * w, 0),
            1 => new Point(w, _rng.NextDouble() * h),
            2 => new Point(_rng.NextDouble() * w, h),
            _ => new Point(0, _rng.NextDouble() * h),
        };
        var angle = Math.Atan2(h / 2 - start.Y, w / 2 - start.X) + (_rng.NextDouble() - 0.5);
        var len = 180 + _rng.NextDouble() * 260;
        var end = new Point(start.X + Math.Cos(angle) * len, start.Y + Math.Sin(angle) * len);
        Bolt(start, end, 1.0);
    }

    /// <summary>A burst of bolts out of a point, used while boosting.</summary>
    public void Burst(Point center, int count = 6)
    {
        if (!_animations || _paused) return;
        for (int i = 0; i < count; i++)
        {
            var a = i * 2 * Math.PI / count + _rng.NextDouble() * 0.6;
            var len = 140 + _rng.NextDouble() * 120;
            Bolt(new Point(center.X + Math.Cos(a) * 40, center.Y + Math.Sin(a) * 40),
                 new Point(center.X + Math.Cos(a) * len, center.Y + Math.Sin(a) * len), 0.9);
        }
    }

    private void Bolt(Point from, Point to, double strength)
    {
        var pts = Jagged(from, to, 5);
        var glow = new Shapes.Polyline
        {
            Points = pts, Stroke = new SolidColorBrush(_boltColor), StrokeThickness = 7,
            Opacity = 0.22 * strength, StrokeLineJoin = PenLineJoin.Round,
        };
        var core = new Shapes.Polyline
        {
            Points = pts, Stroke = new SolidColorBrush(Color.FromRgb(0xE8, 0xFD, 0xFF)), StrokeThickness = 1.6,
            Opacity = 0.9 * strength, StrokeLineJoin = PenLineJoin.Round,
        };
        // A short branch off the middle.
        var mid = pts[pts.Count / 2];
        var branchEnd = new Point(mid.X + (_rng.NextDouble() - 0.5) * 140, mid.Y + (_rng.NextDouble() - 0.5) * 140);
        var branch = new Shapes.Polyline
        {
            Points = Jagged(mid, branchEnd, 3), Stroke = core.Stroke, StrokeThickness = 1,
            Opacity = 0.6 * strength,
        };

        foreach (var s in new[] { glow, core, branch })
        {
            _electric.Children.Add(s);
            // Flicker, then fade out and remove.
            var anim = new DoubleAnimationUsingKeyFrames();
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(s.Opacity, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(s.Opacity * 0.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60))));
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(s.Opacity, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420))));
            var target = s;
            anim.Completed += (_, _) => _electric.Children.Remove(target);
            s.BeginAnimation(UIElement.OpacityProperty, anim);
        }
    }

    private PointCollection Jagged(Point a, Point b, int depth)
    {
        var list = new List<Point> { a, b };
        double spread = (b - a).Length / 4;
        for (int d = 0; d < depth; d++)
        {
            var next = new List<Point> { list[0] };
            for (int i = 0; i < list.Count - 1; i++)
            {
                var p = list[i]; var q = list[i + 1];
                var m = new Point((p.X + q.X) / 2, (p.Y + q.Y) / 2);
                var dir = q - p;
                var normal = new Vector(-dir.Y, dir.X);
                if (normal.Length > 0) normal.Normalize();
                m += normal * ((_rng.NextDouble() - 0.5) * spread);
                next.Add(m);
                next.Add(q);
            }
            list = next;
            spread /= 2;
        }
        var pc = new PointCollection(list);
        pc.Freeze();
        return pc;
    }
}
