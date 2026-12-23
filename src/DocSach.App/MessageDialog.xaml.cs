using System.Windows;

namespace DocSach.App;

/// <summary>A message or a confirmation that follows the app theme.</summary>
public partial class MessageDialog : Window
{
    private MessageDialog(Window owner, string title, string message)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        MessageText.Text = message;
        SourceInitialized += (_, _) => Theme.ApplyTitleBar(this);
    }

    public static void Show(Window owner, string title, string message)
    {
        var dialog = new MessageDialog(owner, title, message);
        dialog.CancelButton.Visibility = Visibility.Collapsed;
        dialog.ConfirmButton.IsCancel = true;
        dialog.ShowDialog();
    }

    public static bool ConfirmDanger(Window owner, string title, string message, string action)
    {
        var dialog = new MessageDialog(owner, title, message);
        dialog.ConfirmButton.Content = action;
        dialog.ConfirmButton.Style = (Style)dialog.FindResource("DangerButton");
        // Enter must not delete anything by accident.
        dialog.ConfirmButton.IsDefault = false;
        dialog.CancelButton.IsDefault = true;
        dialog.Loaded += (_, _) => dialog.CancelButton.Focus();
        return dialog.ShowDialog() == true;
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
