using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DocSach.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace DocSach.App;

/// <summary>Shows the library, and swaps it for the reader while a book is open.</summary>
public partial class MainWindow : Window
{
    internal const string DecorationKey = "decoration";

    private const string SortKey = "sort";
    private const string SortByAuthorValue = "author";

    private static readonly StringComparer Alphabetical = StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), ignoreCase: true);

    private readonly AppPaths _paths;
    private readonly LibraryDatabase _database;
    private readonly ReaderContent _content;
    private readonly WebViewHost _webViews;
    private readonly WebViewBookInspector _inspector;
    private readonly LibraryService _library;

    private IReadOnlyList<Book> _books = [];
    private WebView2? _reader;
    private ReaderSession? _session;
    private string? _openBookId;
    private bool _busy;
    private bool _readyToClose;

    public MainWindow(AppPaths paths, LibraryDatabase database)
    {
        _paths = paths;
        _database = database;
        _content = new ReaderContent(Path.Combine(AppContext.BaseDirectory, "Reader"));
        _webViews = new WebViewHost(paths, _content);
        _inspector = new WebViewBookInspector(_webViews, _content, Dispatcher);
        _library = new LibraryService(paths, database, _inspector);
        InitializeComponent();

        SortByAuthor.IsChecked = database.GetSetting(SortKey) == SortByAuthorValue;
        ShowTheme();
        ShowDecorations();
        _library.PrepareBookFolders();
        ReloadBooks();
        SourceInitialized += (_, _) => Theme.ApplyTitleBar(this);
        PreviewKeyDown += OnKeyDown;
        Closing += OnClosing;
    }

    private BookItem? Selected => BookList.SelectedItem as BookItem;

    private bool IsReading => ReaderView.Visibility == Visibility.Visible;

    // ---- Library

    private void ReloadBooks(string? select = null)
    {
        select ??= Selected?.Book.Id;
        _books = _database.GetBooks();
        ShowBooks(select);
    }

    private void ShowBooks(string? select)
    {
        string query = SearchBox.Text.Trim();
        IEnumerable<Book> shown = _books.Where(book =>
            query.Length == 0 || TextFold.Contains(book.Title, query) || TextFold.Contains(book.Author, query));
        shown = SortByAuthor.IsChecked == true
            // Books without an author go last.
            ? shown.OrderBy(book => book.Author.Length == 0).ThenBy(book => book.Author, Alphabetical).ThenBy(book => book.Title, Alphabetical)
            : shown.OrderBy(book => book.Title, Alphabetical).ThenBy(book => book.Author, Alphabetical);

        List<BookItem> items = [.. shown.Select(book => new BookItem(book, _paths.CoverFile(book)))];
        BookList.ItemsSource = items;
        BookList.SelectedItem = items.Find(item => item.Book.Id == select);

        bool empty = _books.Count == 0;
        EmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyImport.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        // An empty library already shows this button in the middle of the window.
        ImportButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyTitle.Text = empty ? "Thư viện chưa có sách" : "Không tìm thấy sách";
        EmptyText.Text = empty
            ? "Nhập sách EPUB để bắt đầu. Ứng dụng giữ một bản sao riêng, tệp gốc của bạn không bị thay đổi."
            : $"Không có sách nào khớp với “{query}”.";
        if (!_busy)
        {
            StatusText.Text = empty ? "" : items.Count == _books.Count ? $"{_books.Count} cuốn sách" : $"{items.Count} trên {_books.Count} cuốn sách";
        }
    }

    private async void OnImportClick(object sender, RoutedEventArgs e) => await RunAsync(ChooseAndImportAsync);

    private async Task ChooseAndImportAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Chọn sách để nhập",
            Filter = "Sách EPUB|*.epub",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            await ImportAsync(dialog.FileNames);
        }
    }

    private async Task ImportAsync(IReadOnlyList<string> files)
    {
        int imported = 0;
        string? last = null;
        var problems = new StringBuilder();
        try
        {
            for (int index = 0; index < files.Count; index++)
            {
                string name = Path.GetFileName(files[index]);
                StatusText.Text = $"Đang nhập {index + 1}/{files.Count}: {name}";
                try
                {
                    ImportResult result = await _library.ImportAsync(files[index]);
                    last = result.Book.Id;
                    if (result.AlreadyInLibrary)
                    {
                        problems.AppendLine($"• {name}\nĐã có trong thư viện với tên “{result.Book.Title}”.\n");
                    }
                    else
                    {
                        imported++;
                    }
                }
                catch (Exception error)
                {
                    problems.AppendLine($"• {name}\n{ErrorText.Describe(error)}\n");
                }
            }
        }
        finally
        {
            _inspector.Dispose();
        }

        ReloadBooks(last);
        if (BookList.SelectedItem is { } item)
        {
            BookList.ScrollIntoView(item);
        }

        StatusText.Text = imported > 0 ? $"Đã nhập xong {imported} cuốn sách." : "Không có sách mới nào được nhập.";
        if (problems.Length > 0)
        {
            string summary = imported > 0 ? $"Đã nhập {imported} cuốn. Những tệp sau không được nhập:" : "Những tệp sau không được nhập:";
            MessageDialog.Show(this, "Nhập sách", summary + "\n\n" + problems.ToString().TrimEnd());
        }
    }

    private void OnEditClick(object sender, RoutedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (Selected is not { Book: var book })
        {
            return;
        }

        var dialog = new EditBookDialog(this, book);
        if (dialog.ShowDialog() == true)
        {
            Try(() =>
            {
                _library.UpdateDetails(book.Id, dialog.BookTitle, dialog.BookAuthor);
                ReloadBooks(book.Id);
            });
        }
    }

    private async void OnRemoveClick(object sender, RoutedEventArgs e) => await RunAsync(RemoveSelectedAsync);

    private async Task RemoveSelectedAsync()
    {
        if (Selected is not { Book: var book })
        {
            return;
        }

        bool confirmed = MessageDialog.ConfirmDanger(
            this,
            "Xóa khỏi thư viện",
            $"Xóa “{book.Title}” khỏi thư viện?\n\n" +
            "Bản sao trong ứng dụng cùng vị trí đọc, dấu trang, đoạn tô màu và ghi chú của sách này sẽ bị xóa vĩnh viễn. " +
            "Tệp gốc bạn đã nhập không bị ảnh hưởng.",
            "Xóa sách");
        if (confirmed)
        {
            await _library.RemoveAsync(book);
            ReloadBooks();
            StatusText.Text = $"Đã xóa “{book.Title}” khỏi thư viện.";
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ShowBooks(Selected?.Book.Id);

    private void OnSortChanged(object sender, RoutedEventArgs e)
    {
        // Also raised while the window is being built.
        if (IsInitialized && IsLoaded)
        {
            Try(() => _database.SetSetting(SortKey, SortByAuthor.IsChecked == true ? SortByAuthorValue : "title"));
            ShowBooks(Selected?.Book.Id);
        }
    }

    private void OnThemeClick(object sender, RoutedEventArgs e)
    {
        string theme = DarkTheme.IsChecked == true ? Theme.Dark : Theme.Light;
        Theme.Apply(theme);
        ShowDecorations();
        Try(() => _database.SetSetting(ReaderSession.ThemeKey, theme));
    }

    private void OnInfoClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        string repository = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(item => item.Key == "UpdateRepository")?.Value ?? "";
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        UpdateService? updates = repository.Length == 0
            ? null
            : new UpdateService(http, repository, AppContext.BaseDirectory, _paths);
        var dialog = new AboutDialog(this, updates, new TokenStore(_database), _database.GetSetting(DecorationKey) ?? "auto", Decorate);
        dialog.ShowDialog();
        if (dialog.RestartNeeded)
        {
            App.Restart();
        }
    }

    private void Decorate(string choice)
    {
        Season season = SeasonCalendar.Choose(choice, DateOnly.FromDateTime(DateTime.Now));
        Theme.Apply(Theme.Current, season);
        ShowDecorations();
        Try(() => _database.SetSetting(DecorationKey, choice));
    }

    private void ShowDecorations()
    {
        Backdrop.Show(Theme.Season);
        // Leaves room for the garland above the first row, and for the scenery below the last one.
        BookList.Padding = Theme.Season == Season.None ? new Thickness(12) : new Thickness(12, 28, 12, 130);
    }

    private void ShowTheme()
    {
        DarkTheme.IsChecked = Theme.Current == Theme.Dark;
        LightTheme.IsChecked = Theme.Current == Theme.Light;
    }

    // ---- Reader

    private async void OnOpenClick(object sender, RoutedEventArgs e) => await RunAsync(OpenSelectedAsync);

    private async void OnBookDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            await RunAsync(OpenSelectedAsync);
        }
    }

    private async Task OpenSelectedAsync()
    {
        if (Selected is not { Book: var book })
        {
            return;
        }

        string file = _paths.BookFile(book);
        if (!File.Exists(file))
        {
            throw new UserFacingException(
                "Không tìm thấy bản sao của sách này trong thư mục dữ liệu. Hãy nhập lại tệp gốc để khôi phục, " +
                "ghi chú và vị trí đọc vẫn được giữ.");
        }

        StatusText.Text = "Đang mở sách…";
        LibraryView.Visibility = Visibility.Collapsed;
        ReaderView.Visibility = Visibility.Visible;
        try
        {
            WebView2 reader = await GetReaderAsync();
            _openBookId = book.Id;
            _session = new ReaderSession(_database, book, _content.AddBook(book.Id, file));
            _session.CloseRequested += (_, _) => CloseBook();
            _session.ThemeChanged += (_, theme) =>
            {
                Theme.Apply(theme);
                ShowTheme();
                ShowDecorations();
            };
            _session.LinkRequested += (_, link) => Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            reader.CoreWebView2.Navigate(ReaderContent.Origin + "/reader.html");
            Title = book.Title + " – Đọc Sách";
            reader.Focus();
        }
        catch
        {
            CloseBook();
            throw;
        }
    }

    private void CloseBook()
    {
        if (_openBookId is { } id)
        {
            _content.RemoveBook(id);
        }

        _session = null;
        _openBookId = null;
        _reader?.CoreWebView2?.Navigate("about:blank");
        ReaderView.Visibility = Visibility.Collapsed;
        LibraryView.Visibility = Visibility.Visible;
        Title = "Đọc Sách";
        ReloadBooks();
        FocusSelectedBook();
    }

    private async Task<WebView2> GetReaderAsync()
    {
        if (_reader is { CoreWebView2: not null })
        {
            return _reader;
        }

        CoreWebView2Environment environment = await _webViews.GetEnvironmentAsync();
        DiscardReader();
        var reader = new WebView2 { AllowExternalDrop = false };
        ReaderView.Children.Add(reader);
        _reader = reader;
        await reader.EnsureCoreWebView2Async(environment);
        _webViews.Configure(reader.CoreWebView2);
        reader.CoreWebView2.WebMessageReceived += OnReaderMessage;
        reader.CoreWebView2.ProcessFailed += OnReaderFailed;
        return reader;
    }

    private void OnReaderMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_session is { } session
            && e.Source.StartsWith(ReaderContent.Origin + "/", StringComparison.Ordinal)
            && sender is CoreWebView2 browser)
        {
            browser.PostWebMessageAsJson(session.Handle(e.TryGetWebMessageAsString()));
        }
    }

    private void OnReaderFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        // A failed helper process restarts by itself. These two do not.
        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            Dispatcher.BeginInvoke(() =>
            {
                DiscardReader();
                CloseBook();
                MessageDialog.Show(this, "Đọc Sách", "Trình đọc đã dừng đột ngột. Vị trí đọc và ghi chú đã lưu vẫn còn. Hãy mở lại sách.");
            });
        }
    }

    private void DiscardReader()
    {
        ReaderView.Children.Clear();
        _reader?.Dispose();
        _reader = null;
    }

    // ---- Window

    private async void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (IsReading || _busy)
        {
            return;
        }

        bool control = Keyboard.Modifiers == ModifierKeys.Control;
        bool typing = e.OriginalSource is TextBox;
        if (control && e.Key == Key.F)
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (control && e.Key == Key.O)
        {
            e.Handled = true;
            await RunAsync(ChooseAndImportAsync);
        }
        else if (typing && e.Key == Key.Escape)
        {
            e.Handled = true;
            SearchBox.Clear();
        }
        else if (typing && e.Key is Key.Down or Key.Enter)
        {
            e.Handled = true;
            BookList.SelectedIndex = Math.Max(0, BookList.SelectedIndex);
            FocusSelectedBook();
        }
        else if (!typing && Keyboard.Modifiers == ModifierKeys.None && Keyboard.FocusedElement is ListBoxItem)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    e.Handled = true;
                    await RunAsync(OpenSelectedAsync);
                    break;
                case Key.F2:
                    e.Handled = true;
                    EditSelected();
                    break;
                case Key.Delete:
                    e.Handled = true;
                    await RunAsync(RemoveSelectedAsync);
                    break;
            }
        }
    }

    private void FocusSelectedBook()
    {
        BookList.UpdateLayout();
        if (BookList.SelectedItem is { } item && BookList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container)
        {
            container.Focus();
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_readyToClose)
        {
            return;
        }

        if (_busy)
        {
            e.Cancel = true;
            StatusText.Text = "Hãy đợi thao tác hiện tại hoàn tất rồi đóng ứng dụng.";
            return;
        }

        if (_session is null || _reader?.CoreWebView2 is not { } browser)
        {
            return;
        }

        // The page saves the last position first. A page that does not answer must not keep the window open.
        e.Cancel = true;
        _readyToClose = true;
        try
        {
            await browser.CallDevToolsProtocolMethodAsync(
                "Runtime.evaluate",
                """{"expression":"globalThis.flushReader?.()","awaitPromise":true}""").WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // The position saved a moment ago is still there.
        }

        Close();
    }

    /// <summary>Runs one library action at a time and reports any failure in Vietnamese.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        ImportButton.IsEnabled = EmptyImport.IsEnabled = false;
        try
        {
            await action();
        }
        catch (Exception error)
        {
            ReloadBooks();
            StatusText.Text = "";
            MessageDialog.Show(this, "Đọc Sách", ErrorText.Describe(error));
        }
        finally
        {
            _busy = false;
            ImportButton.IsEnabled = EmptyImport.IsEnabled = true;
        }
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (UserFacingException error)
        {
            MessageDialog.Show(this, "Đọc Sách", error.Message);
        }
    }
}
