using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DocSach.Core;

namespace DocSach.App;

/// <summary>One book as the library shows it.</summary>
public sealed class BookItem(Book book, string coverFile)
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private static readonly Brush[] FallbackColors =
        [.. new[] { 0x7A4B3A, 0x3F5B5E, 0x5A5278, 0x6B5B34, 0x3E5F45, 0x75424F }.Select(ToBrush)];

    public Book Book { get; } = book;
    public string Title => Book.Title;
    public string Author => Book.Author;
    public double ProgressPercent => Math.Round(Book.Progress * 100);
    public bool IsStarted => Book.LastOpenedAt is not null;
    public string ProgressText => IsStarted ? $"Đã đọc {ProgressPercent.ToString(Vietnamese)}%" : "Chưa đọc";
    public string Description => string.Join(", ", new[] { Title, Author, ProgressText }.Where(part => part.Length > 0));

    // The same book always gets the same color.
    public Brush FallbackColor => FallbackColors[Convert.ToInt32(Book.Id[..4], 16) % FallbackColors.Length];

    /// <summary>The stored cover, or null when the book has none. Bound asynchronously.</summary>
    public ImageSource? Cover
    {
        get
        {
            try
            {
                // Reading from memory leaves the file free, so the book can be removed at any time.
                using var stream = new MemoryStream(File.ReadAllBytes(coverFile));
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
            {
                return null;
            }
        }
    }

    private static SolidColorBrush ToBrush(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
}
