using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DocSach.Core;

namespace DocSach.App.Decorations;

/// <summary>The holiday scenery behind the books. It rests while the library is out of sight.</summary>
internal sealed class SeasonalBackdrop : Grid
{
    private readonly FallingLayer _falling = new();
    private UIElement? _scene;
    private Season _season;

    public SeasonalBackdrop()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        Children.Add(_falling);
        IsVisibleChanged += (_, _) => UpdateMotion();
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is { } window)
            {
                window.StateChanged += (_, _) => UpdateMotion();
            }

            CacheScene();
            UpdateMotion();
        };
    }

    public void Show(Season season)
    {
        if (season != _season)
        {
            _season = season;
            Children.Remove(_scene);
            _scene = season switch
            {
                Season.Christmas => new ChristmasScene(),
                Season.Tet => new TetScene(),
                _ => null,
            };
            if (_scene is not null)
            {
                Children.Insert(0, _scene);
                CacheScene();
            }
        }

        UpdateMotion();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        CacheScene();
    }

    // Kept as a picture, so that the falling snow does not make Windows draw every tree again.
    private void CacheScene()
    {
        if (((_scene as ChristmasScene)?.StillPart ?? _scene) is { } still)
        {
            still.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
    }

    private void UpdateMotion()
    {
        // Follows the "Animation effects" switch in Windows settings.
        bool moving = IsVisible && SystemParameters.ClientAreaAnimation
            && Window.GetWindow(this)?.WindowState != WindowState.Minimized;
        _falling.Show(_season, moving);
        // The lights stay lit on computers without a graphics card, to leave the processor alone.
        (_scene as ChristmasScene)?.Twinkle(moving && RenderCapability.Tier > 0);
    }
}
