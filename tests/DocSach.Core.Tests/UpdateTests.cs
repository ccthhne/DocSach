using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using DocSach.Core;

namespace DocSach.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Repository = "owner/app";
    private const string PackageLink = "https://api.github.com/repos/owner/app/releases/assets/2";

    private readonly TestLibrary _test = new();
    private readonly string _app;
    private readonly FakeGitHub _gitHub = new();
    private readonly UpdateService _updates;

    public UpdateTests()
    {
        _app = Path.GetDirectoryName(_test.Paths.DataFolder)!;
        Directory.CreateDirectory(Path.Combine(_app, "Reader"));
        File.WriteAllText(Path.Combine(_app, "DocSach.exe"), "old exe");
        File.WriteAllText(Path.Combine(_app, "Reader", "reader.mjs"), "old reader");
        _updates = new UpdateService(new HttpClient(_gitHub), Repository, _app, _test.Paths);
    }

    public void Dispose() => _test.Dispose();

    [Theory]
    [InlineData("1.2.0.0", false)]
    [InlineData("1.3.0", false)]
    [InlineData("1.1.9", true)]
    [InlineData("1.1.0.0", true)]
    public async Task Only_a_newer_release_is_offered(string current, bool expected)
    {
        Publish(("DocSach/DocSach.exe", "new exe"));

        Assert.Equal(expected, await _updates.FindUpdateAsync(Version.Parse(current)) is not null);
    }

    [Fact]
    public async Task An_update_replaces_the_app_and_keeps_the_library()
    {
        Book book = await _test.ImportSampleAsync();
        Publish(("DocSach/DocSach.exe", "new exe"), ("DocSach/Reader/reader.mjs", "new reader"), ("DocSach/Reader/extra.mjs", "extra"));

        await DownloadAsync();
        Assert.Equal("old exe", Read("DocSach.exe"));
        _updates.Install();
        UpdateService.CleanUp(_test.Paths);

        Assert.Equal("new exe", Read("DocSach.exe"));
        Assert.Equal("new reader", Read("Reader", "reader.mjs"));
        Assert.Equal("extra", Read("Reader", "extra.mjs"));
        Assert.False(Directory.Exists(_test.Paths.UpdateFolder));
        Assert.True(File.Exists(_test.Paths.BookFile(_test.Reopen().FindBook(book.Id)!)));
    }

    [Fact]
    public async Task A_failed_install_puts_the_old_version_back()
    {
        // A folder where a file has to go makes the last step fail.
        Directory.CreateDirectory(Path.Combine(_app, "Reader", "blocked.mjs"));
        Publish(("DocSach/DocSach.exe", "new exe"), ("DocSach/Reader/reader.mjs", "new reader"), ("DocSach/Reader/blocked.mjs", "x"));
        await DownloadAsync();

        Assert.Throws<UserFacingException>(_updates.Install);

        Assert.Equal("old exe", Read("DocSach.exe"));
        Assert.Equal("old reader", Read("Reader", "reader.mjs"));
    }

    [Fact]
    public async Task A_package_that_does_not_match_GitHub_is_refused()
    {
        Publish(("DocSach/DocSach.exe", "new exe"));
        _gitHub.Release = _gitHub.Release.Replace("sha256:", "sha256:00", StringComparison.Ordinal);

        await Assert.ThrowsAsync<UserFacingException>(DownloadAsync);

        Assert.False(Directory.Exists(_test.Paths.UpdateFolder));
    }

    [Theory]
    [InlineData("DocSach/readme.txt")]
    [InlineData("DocSach/data/library.db")]
    [InlineData("../outside.txt")]
    public async Task A_package_with_the_wrong_content_is_refused(string entry)
    {
        Publish(entry.Contains("data") ? [("DocSach/DocSach.exe", "x"), (entry, "x")] : [(entry, "x")]);

        Exception error = await Assert.ThrowsAnyAsync<Exception>(DownloadAsync);

        Assert.True(error is UserFacingException or IOException);
        Assert.False(Directory.Exists(_test.Paths.UpdateFolder));
        Assert.True(File.Exists(_test.Paths.DatabaseFile));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "giới hạn")]
    [InlineData(HttpStatusCode.BadGateway, "Không kết nối được")]
    public async Task Failures_are_explained(HttpStatusCode status, string expected)
    {
        _gitHub.Status = status;

        UserFacingException error = await Assert.ThrowsAsync<UserFacingException>(() => _updates.FindUpdateAsync(new Version(1, 0)));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, null, "riêng tư")]
    [InlineData(HttpStatusCode.NotFound, "abc", "không xem được kho")]
    [InlineData(HttpStatusCode.Forbidden, "abc", "không xem được kho")]
    [InlineData(HttpStatusCode.Unauthorized, "abc", "hết hạn")]
    public async Task A_token_is_asked_for_when_GitHub_wants_one(HttpStatusCode status, string? token, string expected)
    {
        _gitHub.Status = status;
        _updates.Token = token;

        UpdateAccessException error = await Assert.ThrowsAsync<UpdateAccessException>(() => _updates.FindUpdateAsync(new Version(1, 0)));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_token_is_sent_with_the_check_and_the_download()
    {
        Publish(("DocSach/DocSach.exe", "new exe"));
        _updates.Token = "abc";

        await DownloadAsync();

        Assert.Equal(["Bearer abc", "Bearer abc"], _gitHub.Authorizations);
    }

    private async Task DownloadAsync() => await _updates.DownloadAsync((await _updates.FindUpdateAsync(new Version(1, 0)))!);

    private string Read(params string[] name) => File.ReadAllText(Path.Combine([_app, .. name]));

    private void Publish(params (string Name, string Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string content) in files)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        _gitHub.Package = stream.ToArray();
        _gitHub.Release = $$"""
            {"tag_name":"v1.2.0","assets":[
              {"name":"DocSach-source.zip","digest":"sha256:00","url":"https://api.github.com/repos/owner/app/releases/assets/1"},
              {"name":"DocSach-portable.zip","digest":"sha256:{{Convert.ToHexStringLower(SHA256.HashData(_gitHub.Package))}}","url":"{{PackageLink}}"}]}
            """;
    }

    private sealed class FakeGitHub : HttpMessageHandler
    {
        public string Release { get; set; } = "";
        public byte[] Package { get; set; } = [];
        public List<string?> Authorizations { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorizations.Add(request.Headers.Authorization?.ToString());
            HttpContent content = request.RequestUri!.AbsoluteUri switch
            {
                "https://api.github.com/repos/owner/app/releases/latest" => new StringContent(Release),
                PackageLink => new ByteArrayContent(Package),
                _ => throw new InvalidOperationException("Unexpected request: " + request.RequestUri),
            };
            return Task.FromResult(new HttpResponseMessage(Status) { Content = content });
        }
    }
}
