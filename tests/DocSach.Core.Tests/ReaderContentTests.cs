using DocSach.Core;

namespace DocSach.Core.Tests;

public sealed class ReaderContentTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("docsach-content-").FullName;
    private readonly ReaderContent _content;

    public ReaderContentTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Reader"));
        File.WriteAllText(Path.Combine(_root, "Reader", "reader.mjs"), "export {}");
        File.WriteAllText(Path.Combine(_root, "secret.txt"), "secret");
        File.WriteAllText(Path.Combine(_root, "book.epub"), "0123456789");
        _content = new ReaderContent(Path.Combine(_root, "Reader"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Scripts_have_the_right_type_and_a_strict_policy()
    {
        ContentResponse response = _content.Get(ReaderContent.Origin + "/reader.mjs");

        Assert.Equal(200, response.StatusCode);
        Assert.Contains("Content-Type: text/javascript", response.Headers);
        Assert.Contains("default-src 'none'; script-src 'self';", response.Headers);
    }

    [Theory]
    [InlineData("https://example.com/reader.mjs", 403)]
    [InlineData("https://docsach.example.evil.com/reader.mjs", 403)]
    [InlineData("https://docsach.example/%2e%2e/secret.txt", 404)]
    [InlineData("https://docsach.example/..%2fsecret.txt", 404)]
    [InlineData("https://docsach.example/book/unknown", 404)]
    public void Everything_else_is_refused(string url, int status) => Assert.Equal(status, _content.Get(url).StatusCode);

    [Fact]
    public void A_served_book_can_still_be_deleted()
    {
        string file = Path.Combine(_root, "book.epub");
        string url = ReaderContent.Origin + _content.AddBook("1", file);
        using Stream body = _content.Get(url).Body!;
        byte[] part = new byte[4];
        body.Position = 3;

        Assert.Equal(4, body.Read(part));
        Assert.Equal("3456"u8.ToArray(), part);
        File.Delete(file);
        _content.RemoveBook("1");
        Assert.Equal(404, _content.Get(url).StatusCode);
    }
}
