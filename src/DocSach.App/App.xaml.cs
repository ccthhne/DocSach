using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using DocSach.Core;

namespace DocSach.App;

public partial class App : Application
{
    private const string AppName = "Đọc Sách";

    private Mutex? _singleInstance;
    private AppPaths? _paths;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnUnhandledException;
        try
        {
            _paths = new AppPaths(AppContext.BaseDirectory);
            if (!ClaimDataFolder(_paths))
            {
                MessageBox.Show("Đọc Sách đang mở sẵn. Hãy chuyển sang cửa sổ đó.", AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            _paths.EnsureWritable();
            var database = new LibraryDatabase(_paths.DatabaseFile);
            database.Initialize();
            Theme.Apply(database.GetSetting(ReaderSession.ThemeKey) ?? Theme.Light);

            var window = new MainWindow(_paths, database);
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
        }
        catch (Exception error)
        {
            Log(error);
            MessageBox.Show(ErrorText.Describe(error), AppName, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    // Two windows writing to one data folder could undo each other's work. Copies of the app in
    // other folders have their own data and may run at the same time.
    private bool ClaimDataFolder(AppPaths paths)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(paths.DataFolder.ToUpperInvariant()));
        _singleInstance = new Mutex(initiallyOwned: true, "DocSach-" + Convert.ToHexString(hash, 0, 16), out bool created);
        return created;
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        MessageBox.Show(ErrorText.Describe(e.Exception), AppName, MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private void Log(Exception error)
    {
        try
        {
            if (_paths is not null)
            {
                File.AppendAllText(_paths.ErrorLogFile, $"{DateTimeOffset.Now:O}\n{error}\n\n");
            }
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
            // The message box still tells the user what happened.
        }
    }
}
