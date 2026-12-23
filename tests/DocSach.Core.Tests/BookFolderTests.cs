using DocSach.Core;
using Microsoft.Data.Sqlite;

namespace DocSach.Core.Tests;

public sealed class BookFolderTests : IDisposable
{
    private readonly TestLibrary _test = new();

    public void Dispose() => _test.Dispose();

    [Theory]
    [InlineData("Phía sau nghi can X", "Phía sau nghi can X")]
    [InlineData("Ai? Là: ai / \"đó\"*", "Ai Là ai đó")]
    [InlineData("Hết...", "Hết")]
    [InlineData(".importing-x", "importing-x")]
    [InlineData("con", "_con")]
    [InlineData("NUL.txt", "_NUL.txt")]
    [InlineData("???", "Sách")]
    [InlineData("..", "Sách")]
    public void Titles_become_names_that_Windows_accepts(string title, string expected) =>
        Assert.Equal(expected, BookFolderName.FromTitle(title));

    [Fact]
    public void Long_titles_are_shortened() => Assert.Equal(80, BookFolderName.FromTitle(new string('a', 300)).Length);

    [Fact]
    public async Task Books_with_the_same_title_get_a_number()
    {
        Book first = await ImportAsync("Trùng tên", "1");
        Book second = await ImportAsync("trùng tên", "2");

        Assert.Equal("Trùng tên", first.Folder);
        Assert.Equal("trùng tên (2)", second.Folder);
        _test.Library.PrepareBookFolders();
        Assert.Equal(["Trùng tên", "trùng tên (2)"], Folders());
    }

    [Fact]
    public async Task Renaming_a_book_renames_its_folder()
    {
        Book book = await ImportAsync("Tên cũ", "1");
        await ImportAsync("Tên mới", "2");

        _test.Library.UpdateDetails(book.Id, "Tên mới", "");

        Assert.Equal(["Tên mới", "Tên mới (2)"], Folders());
        AssertReadable(book.Id, "1");
        await _test.Library.RemoveAsync(_test.Database.FindBook(book.Id)!);
        Assert.Equal(["Tên mới"], Folders());
    }

    [Fact]
    public async Task Libraries_from_the_first_version_keep_everything()
    {
        Book book = await ImportAsync("Phía sau nghi can X", "1");
        _test.Database.SavePosition(book.Id, "{}", 0.42);
        _test.Database.InsertAnnotation(book.Id, new Annotation { Id = "1", Kind = AnnotationKinds.Note, Anchor = "x", Note = "nhớ" });
        Directory.Move(_test.Paths.BookFolder(book), Path.Combine(_test.Paths.BooksFolder, book.Id));
        Execute("ALTER TABLE books DROP COLUMN folder; PRAGMA user_version = 1");

        LibraryDatabase reopened = _test.Reopen();
        new LibraryService(_test.Paths, reopened, _test).PrepareBookFolders();

        Assert.Equal(["Phía sau nghi can X"], Folders());
        AssertReadable(book.Id, "1");
        Assert.True(File.Exists(_test.Paths.CoverFile(reopened.FindBook(book.Id)!)));
        Assert.Equal(0.42, reopened.FindBook(book.Id)!.Progress);
        Assert.Equal("nhớ", Assert.Single(reopened.GetAnnotations(book.Id)).Note);
    }

    [Fact]
    public async Task A_folder_renamed_outside_the_app_is_found_again()
    {
        Book book = await ImportAsync("Tên sách", "1");
        await ImportAsync("Sách khác", "2");
        Directory.Move(_test.Paths.BookFolder(book), Path.Combine(_test.Paths.BooksFolder, "Tôi tự đặt"));

        _test.Library.PrepareBookFolders();

        Assert.Equal(["Sách khác", "Tên sách"], Folders());
        AssertReadable(book.Id, "1");
    }

    private async Task<Book> ImportAsync(string title, string content)
    {
        _test.Inspect = _ => new BookInspection(title, null, [1]);
        return (await _test.Library.ImportAsync(_test.CreateEpub(content + ".epub", content))).Book;
    }

    private void AssertReadable(string id, string source) => Assert.Equal(
        File.ReadAllBytes(Path.Combine(_test.Sources, source + ".epub")),
        File.ReadAllBytes(_test.Paths.BookFile(_test.Reopen().FindBook(id)!)));

    private string[] Folders() =>
        [.. Directory.EnumerateDirectories(_test.Paths.BooksFolder).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={_test.Paths.DatabaseFile};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
