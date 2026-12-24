using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace DocSach.App.Decorations;

public partial class ChristmasScene : UserControl
{
    public ChristmasScene()
    {
        InitializeComponent();
    }

    /// <summary>Everything except the lights, which change all the time.</summary>
    public UIElement StillPart => Still;

    /// <summary>Makes the two sets of lights glow in turn.</summary>
    public void Twinkle(bool on)
    {
        LightsA.BeginAnimation(OpacityProperty, on ? Glow(1, 0.35) : null);
        LightsB.BeginAnimation(OpacityProperty, on ? Glow(0.35, 1) : null);
    }

    private static DoubleAnimation Glow(double from, double to)
    {
        var glow = new DoubleAnimation(from, to, new Duration(TimeSpan.FromSeconds(1.6)))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(glow, 15);
        return glow;
    }
}
