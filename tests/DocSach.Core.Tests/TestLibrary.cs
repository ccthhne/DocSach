using System.IO.Compression;
using DocSach.Core;

namespace DocSach.Core.Tests;

/// <summary>A library in a temporary folder, with small sample books.</summary>
public sealed class TestLibrary : IBookInspector, IDisposable
{
    public TestLibrary()
    {
        Root = Path.Combine(Path.GetTempPath(), "docsach-tests-" + Guid.NewGuid().ToString("N"));
        Sources = Directory.CreateDirectory(Path.Combine(Root, "sources")).FullName;
        Paths = new AppPaths(Path.Combine(Root, "app"));
        Paths.EnsureWritable();
        Database = new LibraryDatabase(Paths.DatabaseFile);
        Database.Initialize();
        Library = new LibraryService(Paths, Database, this);
    }

    public string Root { get; }
    public string Sources { get; }
    public AppPaths Paths { get; }
    public LibraryDatabase Database { get; }
    public LibraryService Library { get; }

    /// <summary>Stands in for the reading engine. Receives the path of the copied book.</summary>
    public Func<string, BookInspection> Inspect { get; set; } = _ => new BookInspection("Tên sách", "Tác giả", [1, 2, 3]);

    public Task<BookInspection> InspectAsync(string filePath, CancellationToken cancellationToken) =>
        Task.FromResult(Inspect(filePath));

    public string CreateEpub(string name = "sach.epub", string content = "Xin chào", string? encryptionAlgorithm = null)
    {
        string path = Path.Combine(Sources, name);
        using ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create);
        Write(archive, "META-INF/container.xml", "<container/>");
        Write(archive, "chapter.xhtml", content);
        if (encryptionAlgorithm is not null)
        {
            Write(archive, "META-INF/encryption.xml", $"""
                <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
                  <enc:EncryptedData><enc:EncryptionMethod Algorithm="{encryptionAlgorithm}"/></enc:EncryptedData>
                </encryption>
                """);
        }

        return path;
    }

    public string CreateFile(string name, string content)
    {
        string path = Path.Combine(Sources, name);
        File.WriteAllText(path, content);
        return path;
    }

    public async Task<Book> ImportSampleAsync() => (await Library.ImportAsync(CreateEpub())).Book;

    /// <summary>Opens the same data folder again, as a restart of the app would.</summary>
    public LibraryDatabase Reopen()
    {
        var database = new LibraryDatabase(Paths.DatabaseFile);
        database.Initialize();
        return database;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);

    private static void Write(ZipArchive archive, string name, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(content);
    }
}
