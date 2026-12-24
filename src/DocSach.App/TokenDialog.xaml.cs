using System.Diagnostics;
using System.Windows;

namespace DocSach.App;

/// <summary>Asks for the GitHub token that lets the app read a private repository.</summary>
public partial class TokenDialog : Window
{
    private const string CreateTokenPage = "https://github.com/settings/personal-access-tokens/new";

    public TokenDialog(Window owner, string reason)
    {
        InitializeComponent();
        Owner = owner;
        ReasonText.Text = reason;
        SourceInitialized += (_, _) => Theme.ApplyTitleBar(this);
        Loaded += (_, _) => TokenBox.Focus();
    }

    public string Token => TokenBox.Password.Trim();

    private void OnTokenChanged(object sender, RoutedEventArgs e) =>
        // A pasted sentence or file is not a token, and would not be a valid request header either.
        ContinueButton.IsEnabled = Token.Length > 0 && Token.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private void OnOpenGitHub(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(CreateTokenPage) { UseShellExecute = true })?.Dispose();

    private void OnContinue(object sender, RoutedEventArgs e) => DialogResult = true;
}
