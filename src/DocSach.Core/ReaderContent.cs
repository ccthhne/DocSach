using System.Collections.Concurrent;

namespace DocSach.Core;

public sealed record ContentResponse(int StatusCode, string Reason, Stream? Body, string Headers);

/// <summary>
/// Serves the reader page and the open book to the embedded browser. Nothing goes over the network:
/// the host name is reserved and every request is answered from disk.
/// </summary>
public sealed class ReaderContent(string readerFolder)
{
    public const string Origin = "https://docsach.example";

    // Books may contain scripts and remote links. Only the app's own scripts may run,
    // and nothing may be loaded from another host.
    private const string SecurityPolicy =
        "default-src 'none'; script-src 'self'; " +
        "style-src 'self' 'unsafe-inline' blob:; img-src 'self' blob: data:; font-src 'self' blob: data:; " +
        "media-src blob:; connect-src 'self' blob:; frame-src blob:; object-src 'none'; base-uri 'none'; form-action 'none'";

    // Fixed here because Windows takes types such as .mjs from the registry, where they are often missing.
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".mjs"] = "text/javascript; charset=utf-8",
    };

    private readonly string _root = Path.GetFullPath(readerFolder);
    private readonly ConcurrentDictionary<string, string> _books = new(StringComparer.Ordinal);

    /// <summary>Makes a book available and returns the URL the reader page uses to load it.</summary>
    public string AddBook(string key, string filePath)
    {
        _books[key] = filePath;
        return "/book/" + key;
    }

    public void RemoveBook(string key) => _books.TryRemove(key, out _);

    public ContentResponse Get(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.GetLeftPart(UriPartial.Authority) != Origin)
        {
            return Refuse(403, "Forbidden");
        }

        string path = Uri.UnescapeDataString(uri.AbsolutePath);
        string? file = path.StartsWith("/book/", StringComparison.Ordinal)
            ? _books.GetValueOrDefault(path["/book/".Length..])
            : ResolveAppFile(path);
        if (file is null || !File.Exists(file))
        {
            return Refuse(404, "Not Found");
        }

        string type = ContentTypes.GetValueOrDefault(Path.GetExtension(file), "application/octet-stream");
        return new ContentResponse(200, "OK", new OnDemandFileStream(file),
            $"Content-Type: {type}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" +
            $"Content-Security-Policy: {SecurityPolicy}");
    }

    private string? ResolveAppFile(string path)
    {
        string file = Path.GetFullPath(Path.Combine(_root, path.TrimStart('/')));
        return file.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? file : null;
    }

    private static ContentResponse Refuse(int status, string reason) => new(status, reason, null, "Content-Type: text/plain");
}
