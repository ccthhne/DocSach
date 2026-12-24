using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using DocSach.Core;

namespace DocSach.App;

/// <summary>Shows the app's name and version, updates the app, and chooses the library's decorations.</summary>
public partial class AboutDialog : Window
{
    private readonly UpdateService? _updates;
    private readonly TokenStore _tokens;
    private readonly Action<string> _decorate;
    private readonly CancellationTokenSource _closing = new();

    /// <param name="owner">The window to open over.</param>
    /// <param name="updates">Null in a build that names no GitHub repository, which hides the update button.</param>
    /// <param name="tokens">Where the token for a private repository is kept.</param>
    /// <param name="decoration">The current choice, as stored in the settings.</param>
    /// <param name="decorate">Receives each new choice right away.</param>
    public AboutDialog(Window owner, UpdateService? updates, TokenStore tokens, string decoration, Action<string> decorate)
    {
        _updates = updates;
        _tokens = tokens;
        _decorate = decorate;
        InitializeComponent();
        Owner = owner;
        AppIcon.Source = LargestIcon();
        VersionText.Text = "Phiên bản " + CurrentVersion.ToString(3);
        UpdateButton.Visibility = updates is null ? Visibility.Collapsed : Visibility.Visible;
        foreach (RadioButton choice in DecorationChoices.Children)
        {
            choice.IsChecked = (string)choice.Tag == decoration;
        }

        SourceInitialized += (_, _) => Theme.ApplyTitleBar(this);
        Closing += OnClosing;
    }

    /// <summary>Whether a new version is in place and only needs a restart.</summary>
    public bool RestartNeeded { get; private set; }

    private static Version CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version!;

    private async void OnCheckForUpdate(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        try
        {
            AppRelease? release = await FindUpdateAsync(_updates!);
            if (release is null)
            {
                UpdateStatus.Visibility = Visibility.Collapsed;
                MessageDialog.Show(this, "Kiểm tra phiên bản", $"Bạn đang dùng phiên bản mới nhất ({CurrentVersion.ToString(3)}).");
                return;
            }

            string name = release.Version.ToString(3);
            ShowStatus($"Đang tải phiên bản {name}…");
            UpdateProgress.IsIndeterminate = false;
            var progress = new Progress<double>(value => UpdateProgress.Value = value);
            await _updates!.DownloadAsync(release, progress, _closing.Token);
            ShowStatus($"Đang cài phiên bản {name}. Ứng dụng sẽ tự mở lại.");
            _updates.Install();
            RestartNeeded = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            // The user closed this dialog or gave no token, so nothing was changed.
            UpdateStatus.Visibility = Visibility.Collapsed;
        }
        catch (Exception error)
        {
            UpdateStatus.Visibility = Visibility.Collapsed;
            MessageDialog.Show(this, "Kiểm tra phiên bản", ErrorText.Describe(error));
        }
        finally
        {
            UpdateButton.IsEnabled = true;
        }
    }

    /// <summary>Asks for a token when GitHub wants one, until it is accepted or the user gives up.</summary>
    private async Task<AppRelease?> FindUpdateAsync(UpdateService updates)
    {
        updates.Token = _tokens.Read();
        bool entered = false;
        while (true)
        {
            ShowStatus("Đang kiểm tra phiên bản…");
            try
            {
                AppRelease? release = await updates.FindUpdateAsync(CurrentVersion, _closing.Token);
                if (entered)
                {
                    _tokens.Save(updates.Token!);
                }

                return release;
            }
            catch (UpdateAccessException error)
            {
                UpdateStatus.Visibility = Visibility.Collapsed;
                var dialog = new TokenDialog(this, error.Message);
                if (dialog.ShowDialog() != true)
                {
                    throw new OperationCanceledException();
                }

                updates.Token = dialog.Token;
                entered = true;
            }
        }
    }

    private void ShowStatus(string text)
    {
        UpdateText.Text = text;
        UpdateProgress.IsIndeterminate = true;
        UpdateStatus.Visibility = Visibility.Visible;
    }

    private void OnDecorationChecked(object sender, RoutedEventArgs e)
    {
        // Also raised while the dialog is being built.
        if (IsLoaded)
        {
            _decorate((string)((RadioButton)sender).Tag);
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e) => _closing.Cancel();

    private static BitmapFrame LargestIcon()
    {
        var decoder = BitmapDecoder.Create(
            new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return decoder.Frames.MaxBy(frame => frame.PixelWidth)!;
    }
}
