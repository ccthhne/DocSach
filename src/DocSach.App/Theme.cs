using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DocSach.Core;

namespace DocSach.App;

/// <summary>Switches the whole app between the Light and Dark palettes, with extra colors for a holiday.</summary>
internal static partial class Theme
{
    public const string Light = "light";
    public const string Dark = "dark";

    // The Light or Dark palette and the control styles, as listed in App.xaml.
    private const int PermanentDictionaries = 2;

    private const int DwmUseImmersiveDarkMode = 20;

    public static string Current { get; private set; } = Light;

    public static Season Season { get; private set; }

    public static void Apply(string theme) => Apply(theme, Season);

    public static void Apply(string theme, Season season)
    {
        Current = theme == Dark ? Dark : Light;
        Season = season;
        string file = Current == Dark ? "Dark" : "Light";
        Collection<ResourceDictionary> palettes = Application.Current.Resources.MergedDictionaries;
        palettes[0] = Load(file);
        // The last dictionary wins, so the holiday only needs to list the colors that it changes.
        while (palettes.Count > PermanentDictionaries)
        {
            palettes.RemoveAt(PermanentDictionaries);
        }

        if (season != Season.None)
        {
            palettes.Add(Load(season + file));
        }

        foreach (Window window in Application.Current.Windows)
        {
            ApplyTitleBar(window);
        }
    }

    private static ResourceDictionary Load(string name) =>
        new() { Source = new Uri($"/Themes/{name}.xaml", UriKind.Relative) };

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
