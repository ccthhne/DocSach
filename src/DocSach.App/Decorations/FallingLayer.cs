using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using DocSach.Core;

namespace DocSach.App.Decorations;

/// <summary>Draws falling snow at Christmas, and peach and apricot petals at Tết.</summary>
internal sealed class FallingLayer : FrameworkElement
{
    private const int MaxFlakes = 120;
    private const double AreaPerSnowflake = 9000;
    private const double AreaPerPetal = 26000;

    private static readonly Geometry Petal = Frozen(Geometry.Parse("M0,-6 C4.6,-4.6 4.6,3 0,6 C-4.6,3 -4.6,-4.6 0,-6 Z"));
    private static readonly Color Peach = Color.FromRgb(0xF2, 0x8D, 0xA5);
    private static readonly Color Apricot = Color.FromRgb(0xF3, 0xC2, 0x35);

    // Thirty frames a second look smooth at this speed and cost half as much as the default sixty.
    // Computers that draw without a graphics card get fewer, because each frame costs them much more.
    private static readonly TimeSpan FrameTime = TimeSpan.FromMilliseconds(RenderCapability.Tier == 0 ? 80 : 32);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Flake[] _flakes = [.. Enumerable.Range(0, MaxFlakes).Select(_ => Flake.Random())];
    private readonly Brush[] _brushes = new Brush[MaxFlakes];
    private Season _season;
    private bool _moving;
    private TimeSpan _lastFrame;

    public FallingLayer()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    public void Show(Season season, bool moving)
    {
        _season = season;
        ChooseBrushes();
        moving &= season != Season.None;
        if (moving != _moving)
        {
            _moving = moving;
            if (moving)
            {
                _clock.Start();
                CompositionTarget.Rendering += OnRendering;
            }
            else
            {
                _clock.Stop();
                CompositionTarget.Rendering -= OnRendering;
            }
        }

        InvalidateVisual();
    }

    // Transparent brushes are far cheaper to draw with than PushOpacity, which needs a separate surface each time.
    private void ChooseBrushes()
    {
        if (_season == Season.None)
        {
            return;
        }

        Color snow = _season == Season.Christmas ? ((SolidColorBrush)FindResource("FlakeBrush")).Color : default;
        for (int index = 0; index < MaxFlakes; index++)
        {
            Color color = _season == Season.Christmas ? snow : index % 3 == 0 ? Apricot : Peach;
            color.A = (byte)(255 * (0.4 + (0.55 * _flakes[index].Depth)));
            _brushes[index] = Frozen(new SolidColorBrush(color));
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // A little early is fine. Otherwise frames that arrive every 16 ms would be used only every third time.
        if (_clock.Elapsed - _lastFrame >= FrameTime - TimeSpan.FromMilliseconds(3))
        {
            _lastFrame = _clock.Elapsed;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (_season == Season.None || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        bool snow = _season == Season.Christmas;
        double time = _clock.Elapsed.TotalSeconds;
        int count = (int)Math.Min(MaxFlakes, ActualWidth * ActualHeight / (snow ? AreaPerSnowflake : AreaPerPetal));
        for (int index = 0; index < count; index++)
        {
            Flake flake = _flakes[index];
            // Near flakes are larger, faster and clearer than far ones.
            double fallen = flake.Y + (time * (22 + (38 * flake.Depth)) / (ActualHeight + 40));
            double y = ((fallen - Math.Floor(fallen)) * (ActualHeight + 40)) - 20;
            double x = (flake.X * ActualWidth) + (Math.Sin((time * flake.Sway) + flake.Phase) * (10 + (16 * flake.Depth)));
            if (snow)
            {
                double radius = 1.2 + (2.4 * flake.Depth);
                drawingContext.DrawEllipse(_brushes[index], null, new Point(x, y), radius, radius);
            }
            else
            {
                double size = 0.7 + (0.6 * flake.Depth);
                double angle = (flake.Phase * 57) + (time * 40 * flake.Sway);
                var place = new TransformGroup
                {
                    Children =
                    {
                        new ScaleTransform(size, size),
                        new RotateTransform(angle),
                        new TranslateTransform(x, y),
                    },
                };
                drawingContext.PushTransform(place);
                drawingContext.DrawGeometry(_brushes[index], null, Petal);
                drawingContext.Pop();
            }
        }
    }

    private static T Frozen<T>(T item) where T : Freezable
    {
        item.Freeze();
        return item;
    }

    private readonly record struct Flake(double X, double Y, double Depth, double Sway, double Phase)
    {
        public static Flake Random()
        {
            Random random = System.Random.Shared;
            return new Flake(
                random.NextDouble(),
                random.NextDouble(),
                random.NextDouble(),
                0.4 + (0.7 * random.NextDouble()),
                2 * Math.PI * random.NextDouble());
        }
    }
}
