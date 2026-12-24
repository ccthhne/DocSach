using System.Diagnostics;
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
    private const string RestartArgument = "--restarted";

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
            if (!ClaimDataFolder(_paths, wait: e.Args.Contains(RestartArgument)))
            {
                MessageBox.Show("Đọc Sách đang mở sẵn. Hãy chuyển sang cửa sổ đó.", AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            _paths.EnsureWritable();
            UpdateService.CleanUp(_paths);
            var database = new LibraryDatabase(_paths.DatabaseFile);
            database.Initialize();
            Theme.Apply(
                database.GetSetting(ReaderSession.ThemeKey) ?? Theme.Light,
                SeasonCalendar.Choose(database.GetSetting(DocSach.App.MainWindow.DecorationKey), DateOnly.FromDateTime(DateTime.Now)));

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
    private bool ClaimDataFolder(AppPaths paths, bool wait)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(paths.DataFolder.ToUpperInvariant()));
        string name = "DocSach-" + Convert.ToHexString(hash, 0, 16);
        // After an update, the old version may need a moment to close.
        for (int attempt = wait ? 100 : 1; attempt > 0; attempt--)
        {
            _singleInstance = new Mutex(initiallyOwned: true, name, out bool created);
            if (created)
            {
                return true;
            }

            _singleInstance.Dispose();
            _singleInstance = null;
            if (attempt > 1)
            {
                Thread.Sleep(100);
            }
        }

        return false;
    }

    /// <summary>Closes the app and opens the version that is now on disk.</summary>
    internal static void Restart()
    {
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, RestartArgument) { UseShellExecute = false })?.Dispose();
        Current.Shutdown();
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
