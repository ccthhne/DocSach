using System.Text.Json;
using DocSach.Core;

namespace DocSach.Core.Tests;

/// <summary>Sends the same messages as the reader page, then reopens the data folder to check what was kept.</summary>
public sealed class ReaderSessionTests : IDisposable
{
    private readonly TestLibrary _test = new();

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Reading_position_is_restored_after_a_restart()
    {
        Book book = await _test.ImportSampleAsync();
        Call(Session(book), "savePosition", new { position = """{"cfi":"epubcfi(/6/4!/4/2)"}""", progress = 0.37 });

        JsonElement opened = Call(new ReaderSession(_test.Reopen(), book, "/book/1"), "open", new { });

        Assert.Equal("""{"cfi":"epubcfi(/6/4!/4/2)"}""", opened.GetProperty("position").GetString());
        Assert.Equal(0.37, _test.Reopen().FindBook(book.Id)!.Progress);
        Assert.NotNull(_test.Reopen().FindBook(book.Id)!.LastOpenedAt);
    }

    [Fact]
    public async Task Bookmarks_highlights_and_notes_are_kept_after_a_restart()
    {
        Book book = await _test.ImportSampleAsync();
        ReaderSession session = Session(book);
        Call(session, "addAnnotation", new { kind = "bookmark", anchor = "a", label = "Chương 1" });
        Call(session, "addAnnotation", new { kind = "highlight", anchor = "b", text = "đoạn văn", color = "#f5c518", note = "ý hay" });
        Call(session, "addAnnotation", new { kind = "note", anchor = "c", note = "ghi nhớ" });

        IReadOnlyList<Annotation> stored = _test.Reopen().GetAnnotations(book.Id);

        Assert.Equal(["bookmark", "highlight", "note"], stored.Select(item => item.Kind));
        Assert.Equal("Chương 1", stored[0].Label);
        Assert.Equal(("đoạn văn", "#f5c518", "ý hay"), (stored[1].Text, stored[1].Color, stored[1].Note));
        Assert.Equal("ghi nhớ", stored[2].Note);
    }

    [Fact]
    public async Task Notes_can_be_edited_and_deleted()
    {
        Book book = await _test.ImportSampleAsync();
        ReaderSession session = Session(book);
        string? id = Call(session, "addAnnotation", new { kind = "note", anchor = "a", note = "cũ" }).GetProperty("id").GetString();

        Call(session, "updateAnnotation", new { id, note = "mới", color = "" });
        Assert.Equal("mới", Assert.Single(_test.Reopen().GetAnnotations(book.Id)).Note);

        Call(session, "deleteAnnotation", new { id });
        Assert.Empty(_test.Reopen().GetAnnotations(book.Id));
    }

    [Fact]
    public async Task One_book_cannot_change_the_notes_of_another()
    {
        Book first = await _test.ImportSampleAsync();
        Book second = (await _test.Library.ImportAsync(_test.CreateEpub("khac.epub", "Khác"))).Book;
        string? id = Call(Session(first), "addAnnotation", new { kind = "note", anchor = "a", note = "giữ" }).GetProperty("id").GetString();

        Call(Session(second), "deleteAnnotation", new { id });
        string reply = Send(Session(second), "updateAnnotation", new { id, note = "x", color = "" });

        Assert.Contains("error", reply);
        Assert.Equal("giữ", Assert.Single(_test.Database.GetAnnotations(first.Id)).Note);
    }

    [Fact]
    public async Task Settings_and_theme_are_kept_and_shared_by_all_books()
    {
        Book book = await _test.ImportSampleAsync();
        ReaderSession session = Session(book);
        string? announced = null;
        session.ThemeChanged += (_, theme) => announced = theme;
        Call(session, "saveSettings", new { settings = new { fontSize = 140 } });
        Call(session, "setTheme", new { theme = "dark" });

        JsonElement opened = Call(new ReaderSession(_test.Reopen(), book, "/book/1"), "open", new { });

        Assert.Equal("dark", announced);
        Assert.Equal("dark", opened.GetProperty("theme").GetString());
        Assert.Equal(140, opened.GetProperty("settings").GetProperty("fontSize").GetInt32());
    }

    [Fact]
    public async Task Only_web_links_can_leave_the_app()
    {
        ReaderSession session = Session(await _test.ImportSampleAsync());
        var opened = new List<Uri>();
        session.LinkRequested += (_, link) => opened.Add(link);

        foreach (string url in new[] { "https://example.com/a", "file:///C:/Windows/notepad.exe", "ms-settings:", "calc.exe" })
        {
            Call(session, "openLink", new { url });
        }

        Assert.Equal("https://example.com/a", Assert.Single(opened).AbsoluteUri);
    }

    [Fact]
    public void A_database_from_a_newer_version_is_not_touched()
    {
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_test.Paths.DatabaseFile};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }

        var error = Assert.Throws<UserFacingException>(() => _test.Reopen());
        Assert.Contains("mới hơn", error.Message);
    }

    [Fact]
    public void A_damaged_database_is_reported_and_not_replaced()
    {
        File.WriteAllText(_test.Paths.DatabaseFile, new string('x', 5000));

        Assert.Throws<UserFacingException>(() => _test.Reopen());
        Assert.Equal(5000, new FileInfo(_test.Paths.DatabaseFile).Length);
    }

    private ReaderSession Session(Book book) => new(_test.Database, book, "/book/1");

    private static string Send(ReaderSession session, string method, object args) =>
        session.Handle(JsonSerializer.Serialize(new { id = 7, method, @params = args }));

    private static JsonElement Call(ReaderSession session, string method, object args)
    {
        JsonElement reply = JsonDocument.Parse(Send(session, method, args)).RootElement;
        Assert.False(reply.TryGetProperty("error", out JsonElement error), error.ToString());
        Assert.Equal(7, reply.GetProperty("id").GetInt32());
        return reply.GetProperty("result");
    }
}
