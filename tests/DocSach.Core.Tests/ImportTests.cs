using DocSach.Core;

namespace DocSach.Core.Tests;

public sealed class ImportTests : IDisposable
{
    private readonly TestLibrary _test = new();

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Import_copies_the_book_and_leaves_the_original_alone()
    {
        string source = _test.CreateEpub();
        byte[] original = File.ReadAllBytes(source);

        ImportResult result = await _test.Library.ImportAsync(source);

        Assert.False(result.AlreadyInLibrary);
        Assert.Equal("Tên sách", result.Book.Title);
        Assert.Equal("Tác giả", result.Book.Author);
        Assert.Equal(original, File.ReadAllBytes(source));
        File.Delete(source);
        Assert.Equal(original, File.ReadAllBytes(_test.Paths.BookFile(result.Book)));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(_test.Paths.CoverFile(result.Book)));
        Assert.Equal(result.Book, Assert.Single(_test.Reopen().GetBooks()));
    }

    [Fact]
    public async Task Import_opens_the_copy_before_the_book_is_recorded()
    {
        string source = _test.CreateEpub();
        _test.Inspect = path =>
        {
            Assert.NotEqual(source, path);
            Assert.StartsWith(_test.Paths.BooksFolder, path, StringComparison.Ordinal);
            Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(path));
            Assert.Empty(_test.Database.GetBooks());
            return new BookInspection("A", null, null);
        };

        await _test.Library.ImportAsync(source);

        Assert.Single(_test.Database.GetBooks());
    }

    [Fact]
    public async Task A_book_that_does_not_open_leaves_nothing_behind()
    {
        string source = _test.CreateEpub();
        _test.Inspect = _ => throw new UserFacingException("Không mở được sách.");

        await Assert.ThrowsAsync<UserFacingException>(() => _test.Library.ImportAsync(source));

        Assert.Empty(_test.Database.GetBooks());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_test.Paths.BooksFolder));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task The_file_name_is_used_when_the_title_is_missing()
    {
        _test.Inspect = _ => new BookInspection("  ", null, null);

        ImportResult result = await _test.Library.ImportAsync(_test.CreateEpub("Dế Mèn phiêu lưu ký.epub"));

        Assert.Equal("Dế Mèn phiêu lưu ký", result.Book.Title);
        Assert.Equal("", result.Book.Author);
        Assert.False(File.Exists(_test.Paths.CoverFile(result.Book)));
    }

    [Fact]
    public async Task The_same_file_is_imported_only_once()
    {
        string source = _test.CreateEpub();
        ImportResult first = await _test.Library.ImportAsync(source);

        ImportResult second = await _test.Library.ImportAsync(source);

        Assert.True(second.AlreadyInLibrary);
        Assert.Equal(first.Book.Id, second.Book.Id);
        Assert.Single(_test.Database.GetBooks());
        Assert.Single(Directory.EnumerateDirectories(_test.Paths.BooksFolder));
    }

    [Fact]
    public async Task Importing_again_repairs_a_lost_copy_and_keeps_reading_data()
    {
        string source = _test.CreateEpub();
        Book book = (await _test.Library.ImportAsync(source)).Book;
        _test.Database.SavePosition(book.Id, "{}", 0.4);
        File.Delete(_test.Paths.BookFile(book));

        ImportResult repaired = await _test.Library.ImportAsync(source);

        Assert.Equal(book.Id, repaired.Book.Id);
        Assert.True(File.Exists(_test.Paths.BookFile(book)));
        Assert.Equal(0.4, _test.Database.FindBook(book.Id)!.Progress);
    }

    [Theory]
    [InlineData("a.txt", "text", "không được hỗ trợ")]
    [InlineData("a.pdf", "%PDF-1.7", "chỉ đọc sách EPUB")]
    [InlineData("a.epub", "not a zip", "bị hỏng")]
    [InlineData("b.epub", "", "Tệp trống")]
    public async Task Invalid_files_are_refused_with_a_clear_message(string name, string content, string expected)
    {
        var error = await Assert.ThrowsAsync<UserFacingException>(() => _test.Library.ImportAsync(_test.CreateFile(name, content)));

        Assert.Contains(expected, error.Message);
        Assert.Empty(_test.Database.GetBooks());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_test.Paths.BooksFolder));
    }

    [Fact]
    public async Task Protected_books_are_refused_but_obfuscated_fonts_are_not()
    {
        string locked = _test.CreateEpub("khoa.epub", encryptionAlgorithm: "http://www.w3.org/2001/04/xmlenc#aes128-cbc");
        string fonts = _test.CreateEpub("phong.epub", encryptionAlgorithm: "http://www.idpf.org/2008/embedding");

        var error = await Assert.ThrowsAsync<UserFacingException>(() => _test.Library.ImportAsync(locked));
        await _test.Library.ImportAsync(fonts);

        Assert.Contains("DRM", error.Message);
        Assert.Single(_test.Database.GetBooks());
    }

    [Fact]
    public async Task Removing_a_book_deletes_the_copy_and_its_data_only()
    {
        string source = _test.CreateEpub();
        Book book = (await _test.Library.ImportAsync(source)).Book;
        Book other = (await _test.Library.ImportAsync(_test.CreateEpub("khac.epub", "Khác"))).Book;
        _test.Database.InsertAnnotation(book.Id, new Annotation { Id = "1", Kind = AnnotationKinds.Bookmark, Anchor = "x" });

        await _test.Library.RemoveAsync(book);

        Assert.True(File.Exists(source));
        Assert.False(Directory.Exists(_test.Paths.BookFolder(book)));
        Assert.Empty(_test.Database.GetAnnotations(book.Id));
        Assert.Equal(other.Id, Assert.Single(_test.Database.GetBooks()).Id);
        Assert.True(File.Exists(_test.Paths.BookFile(other)));
    }

    [Fact]
    public async Task Startup_clears_unfinished_work_but_never_a_real_book()
    {
        Book book = await _test.ImportSampleAsync();
        Book interrupted = (await _test.Library.ImportAsync(_test.CreateEpub("khac.epub", "Khác"))).Book;
        // The app stopped in the middle of an import, and between the two steps of a removal.
        Directory.CreateDirectory(Path.Combine(_test.Paths.BooksFolder, ".importing-" + Guid.NewGuid().ToString("N")));
        Directory.Move(_test.Paths.BookFolder(interrupted), Path.Combine(_test.Paths.BooksFolder, ".deleting-" + interrupted.Id));
        string unknown = Directory.CreateDirectory(Path.Combine(_test.Paths.BooksFolder, "của tôi")).FullName;

        _test.Library.PrepareBookFolders();

        Assert.True(File.Exists(_test.Paths.BookFile(book)));
        Assert.True(File.Exists(_test.Paths.BookFile(interrupted)));
        Assert.True(Directory.Exists(unknown));
        Assert.Equal(3, Directory.EnumerateDirectories(_test.Paths.BooksFolder).Count());
    }

    [Fact]
    public async Task Details_can_be_edited_but_the_title_cannot_be_empty()
    {
        Book book = await _test.ImportSampleAsync();

        _test.Library.UpdateDetails(book.Id, "  Tên  mới ", " Người viết ");

        Assert.Equal("Tên mới", _test.Database.FindBook(book.Id)!.Title);
        Assert.Equal("Người viết", _test.Database.FindBook(book.Id)!.Author);
        Assert.Throws<UserFacingException>(() => _test.Library.UpdateDetails(book.Id, " ", ""));
    }
}
