using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DocSach.App;

/// <summary>Switches the whole app between the Light and Dark palettes.</summary>
internal static partial class Theme
{
    public const string Light = "light";
    public const string Dark = "dark";

    private const int DwmUseImmersiveDarkMode = 20;

    public static string Current { get; private set; } = Light;

    public static void Apply(string theme)
    {
        Current = theme == Dark ? Dark : Light;
        string file = Current == Dark ? "Dark" : "Light";
        Application.Current.Resources.MergedDictionaries[0] =
            new ResourceDictionary { Source = new Uri($"/Themes/{file}.xaml", UriKind.Relative) };
        foreach (Window window in Application.Current.Windows)
        {
            ApplyTitleBar(window);
        }
    }

    /// <summary>Windows draws the title bar itself, so it has to be told about the dark theme.</summary>
    public static void ApplyTitleBar(Window window)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle != 0)
        {
            int dark = Current == Dark ? 1 : 0;
            _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
