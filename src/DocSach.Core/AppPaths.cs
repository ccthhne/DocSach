namespace DocSach.Core;

/// <summary>Every path the app writes to. All of them live under one data folder.</summary>
public sealed class AppPaths
{
    public const string DataFolderName = "data";

    public AppPaths(string applicationFolder)
    {
        DataFolder = Path.Combine(Path.GetFullPath(applicationFolder), DataFolderName);
    }

    public string DataFolder { get; }
    public string DatabaseFile => Path.Combine(DataFolder, "library.db");
    public string BooksFolder => Path.Combine(DataFolder, "books");
    public string WebViewFolder => Path.Combine(DataFolder, "webview2");
    public string UpdateFolder => Path.Combine(DataFolder, "update");
    public string ErrorLogFile => Path.Combine(DataFolder, "error.log");

    public string BookFolder(Book book) => Path.Combine(BooksFolder, SafeName(book.Folder));

    public string BookFile(Book book) => Path.Combine(BookFolder(book), BookFileName);

    public string CoverFile(Book book) => Path.Combine(BookFolder(book), CoverFileName);

    internal const string CoverFileName = "cover.jpg";

    internal const string BookFileName = "book.epub";

    /// <summary>Creates the data folder and proves that it is writable.</summary>
    /// <exception cref="UserFacingException">The app sits in a protected folder.</exception>
    public void EnsureWritable()
    {
        try
        {
            Directory.CreateDirectory(BooksFolder);
            string probe = Path.Combine(DataFolder, ".write-test-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new UserFacingException(
                $"Không ghi được vào thư mục dữ liệu:\n{DataFolder}\n\n" +
                "Hãy chuyển cả thư mục ứng dụng đến nơi bạn có quyền ghi, ví dụ D:\\DocSach. " +
                "Không đặt ứng dụng trong Program Files.",
                error);
        }
    }

    // The app never stores anything but a plain folder name, so anything else is a tampered database.
    private static string SafeName(string folder) =>
        folder.Length > 0 && folder.Trim('.', ' ').Length > 0 && folder.IndexOfAny(['/', '\\', ':']) < 0
            ? folder
            : throw new ArgumentException("Invalid book folder.", nameof(folder));
}
