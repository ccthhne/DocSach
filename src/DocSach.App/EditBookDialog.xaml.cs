using System.Windows;
using System.Windows.Controls;
using DocSach.Core;

namespace DocSach.App;

public partial class EditBookDialog : Window
{
    public EditBookDialog(Window owner, Book book)
    {
        InitializeComponent();
        Owner = owner;
        TitleBox.Text = book.Title;
        AuthorBox.Text = book.Author;
        FileText.Text = "Tệp đã nhập: " + book.OriginalFileName;
        SourceInitialized += (_, _) => Theme.ApplyTitleBar(this);
        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    public string BookTitle => TitleBox.Text;
    public string BookAuthor => AuthorBox.Text;

    private void OnTitleChanged(object sender, TextChangedEventArgs e) =>
        SaveButton.IsEnabled = !string.IsNullOrWhiteSpace(TitleBox.Text);

    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;
}
