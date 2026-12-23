using System.Security.Cryptography;

namespace DocSach.Core;

public sealed record ImportResult(Book Book, bool AlreadyInLibrary);

/// <summary>Imports, edits and removes the books that the app manages.</summary>
public sealed class LibraryService(AppPaths paths, LibraryDatabase database, IBookInspector inspector)
{
    // Unfinished work uses these prefixes, so startup can clear it without touching a real book.
    private const string ImportingPrefix = ".importing-";
    private const string DeletingPrefix = ".deleting-";

    /// <summary>
    /// Runs at startup. Clears copies left by an interrupted import or removal, finds books whose folder
    /// was renamed outside the app, and names every folder after its book.
    /// </summary>
    public void PrepareBookFolders()
    {
        FinishInterruptedWork();
        FindMovedBooks();
        foreach (Book book in database.GetBooks())
        {
            NameFolderAfterTitle(book);
        }
    }

    private void FinishInterruptedWork()
    {
        foreach (string folder in Directory.EnumerateDirectories(paths.BooksFolder).ToList())
        {
            string name = Path.GetFileName(folder);
            if (name.StartsWith(DeletingPrefix, StringComparison.Ordinal)
                && database.FindBook(name[DeletingPrefix.Length..]) is { } book)
            {
                // The removal never reached the database, so the book is still in the library.
                if (!Directory.Exists(paths.BookFolder(book)))
                {
                    TryIgnoringIo(() => Directory.Move(folder, paths.BookFolder(book)));
                }
            }
            else if (name.StartsWith(ImportingPrefix, StringComparison.Ordinal)
                || name.StartsWith(DeletingPrefix, StringComparison.Ordinal))
            {
                TryIgnoringIo(() => Directory.Delete(folder, recursive: true));
            }
        }
    }

    // Readable names invite renaming in Explorer. The content still tells which book a folder holds.
    // This also covers a crash between renaming a folder and recording its new name.
    private void FindMovedBooks()
    {
        IReadOnlyList<Book> books = database.GetBooks();
        List<Book> missing = [.. books.Where(book => !File.Exists(paths.BookFile(book)))];
        if (missing.Count == 0)
        {
            return;
        }

        var known = books.Select(book => book.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in Directory.EnumerateDirectories(paths.BooksFolder).ToList())
        {
            string file = Path.Combine(folder, AppPaths.BookFileName);
            if (known.Contains(Path.GetFileName(folder)) || !File.Exists(file))
            {
                continue;
            }

            TryIgnoringIo(() =>
            {
                string hash;
                using (FileStream stream = File.OpenRead(file))
                {
                    hash = Convert.ToHexString(SHA256.HashData(stream));
                }

                if (missing.Find(book => book.Sha256 == hash) is { } book)
                {
                    database.UpdateBookFolder(book.Id, Path.GetFileName(folder));
                    missing.Remove(book);
                }
            });
        }
    }

    // A folder that cannot be renamed now keeps working under its old name until the next start.
    private void NameFolderAfterTitle(Book book)
    {
        string name = BookFolderName.FromTitle(book.Title);
        string current = paths.BookFolder(book);
        if (BookFolderName.Matches(book.Folder, name) || !Directory.Exists(current))
        {
            return;
        }

        string folder = ChooseFolder(name, book);
        string target = Path.Combine(paths.BooksFolder, folder);
        TryIgnoringIo(() =>
        {
            Directory.Move(current, target);
            try
            {
                database.UpdateBookFolder(book.Id, folder);
            }
            catch
            {
                TryIgnoringIo(() => Directory.Move(target, current));
                throw;
            }
        });
    }

    private string ChooseFolder(string name, Book? renamed = null)
    {
        // A name also counts as taken when its folder is missing, because that book may still be repaired.
        var taken = database.GetBooks().Where(book => book.Id != renamed?.Id)
            .Select(book => book.Folder)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return BookFolderName.MakeUnique(name, candidate =>
            taken.Contains(candidate)
            || (Path.Exists(Path.Combine(paths.BooksFolder, candidate))
                // Changing only upper and lower case keeps the same folder on Windows.
                && !candidate.Equals(renamed?.Folder, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Copies a book into the library. The book is recorded only after the copy matches the original
    /// and the reading engine has opened the copy. The original file is never changed.
    /// </summary>
    public async Task<ImportResult> ImportAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        BookFileValidator.CheckExtension(sourcePath);
        string id = Guid.NewGuid().ToString("N");
        string workFolder = Path.Combine(paths.BooksFolder, ImportingPrefix + id);
        try
        {
            Directory.CreateDirectory(workFolder);
            string copy = Path.Combine(workFolder, AppPaths.BookFileName);
            string hash = await CopyAsync(sourcePath, copy, cancellationToken).ConfigureAwait(false);
            if (await HashAsync(copy, cancellationToken).ConfigureAwait(false) != hash)
            {
                throw new UserFacingException("Bản sao không khớp với tệp gốc. Hãy thử nhập lại.");
            }

            if (database.FindBookByHash(hash) is { } existing)
            {
                if (!File.Exists(paths.BookFile(existing)))
                {
                    // The managed copy was lost, so importing the same file again repairs the book.
                    Directory.CreateDirectory(paths.BookFolder(existing));
                    File.Move(copy, paths.BookFile(existing));
                    return new ImportResult(existing, AlreadyInLibrary: false);
                }

                return new ImportResult(existing, AlreadyInLibrary: true);
            }

            BookFileValidator.Validate(copy);
            BookInspection details = await inspector.InspectAsync(copy, cancellationToken).ConfigureAwait(false);
            if (details.CoverJpeg is { Length: > 0 } cover)
            {
                await File.WriteAllBytesAsync(Path.Combine(workFolder, AppPaths.CoverFileName), cover, cancellationToken)
                    .ConfigureAwait(false);
            }

            string title = Clean(details.Title) is { Length: > 0 } found ? found : Path.GetFileNameWithoutExtension(sourcePath);
            var book = new Book
            {
                Id = id,
                Folder = ChooseFolder(BookFolderName.FromTitle(title)),
                Title = title,
                Author = Clean(details.Author),
                OriginalFileName = Path.GetFileName(sourcePath),
                Sha256 = hash,
                AddedAt = DateTimeOffset.UtcNow,
            };
            string finalFolder = paths.BookFolder(book);
            await MoveFolderAsync(workFolder, finalFolder).ConfigureAwait(false);
            try
            {
                database.InsertBook(book);
            }
            catch
            {
                TryIgnoringIo(() => Directory.Delete(finalFolder, recursive: true));
                throw;
            }

            return new ImportResult(book, AlreadyInLibrary: false);
        }
        finally
        {
            if (Directory.Exists(workFolder))
            {
                TryIgnoringIo(() => Directory.Delete(workFolder, recursive: true));
            }
        }
    }

    /// <exception cref="UserFacingException">The title is empty.</exception>
    public void UpdateDetails(string bookId, string title, string author)
    {
        title = Clean(title);
        if (title.Length == 0)
        {
            throw new UserFacingException("Tên sách không được để trống.");
        }

        database.UpdateBookDetails(bookId, title, Clean(author));
        if (database.FindBook(bookId) is { } book)
        {
            NameFolderAfterTitle(book);
        }
    }

    /// <summary>Removes the app's copy together with its reading data. The original file is not touched.</summary>
    public async Task RemoveAsync(Book book)
    {
        string folder = paths.BookFolder(book);
        string doomed = Path.Combine(paths.BooksFolder, DeletingPrefix + book.Id);
        bool moved = Directory.Exists(folder);
        if (moved)
        {
            // Moving first means that a locked file stops the removal before anything is lost.
            await MoveFolderAsync(folder, doomed).ConfigureAwait(false);
        }

        try
        {
            database.DeleteBook(book.Id);
        }
        catch
        {
            if (moved)
            {
                TryIgnoringIo(() => Directory.Move(doomed, folder));
            }

            throw;
        }

        if (moved)
        {
            // If this fails, the next start finishes the job.
            TryIgnoringIo(() => Directory.Delete(doomed, recursive: true));
        }
    }

    private static async Task<string> CopyAsync(string source, string destination, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 17, useAsync: true);
        await using (input.ConfigureAwait(false))
        {
            var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 17, useAsync: true);
            await using (output.ConfigureAwait(false))
            {
                byte[] buffer = new byte[1 << 17];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                output.Flush(flushToDisk: true);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        FileStream stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }
    }

    // Antivirus scanners often hold a new file for a moment, so a failed move is retried.
    private static async Task MoveFolderAsync(string source, string destination)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && attempt < 5)
            {
                await Task.Delay(200 * attempt).ConfigureAwait(false);
            }
        }
    }

    private static string Clean(string? text) =>
        string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace("\0", "");

    private static void TryIgnoringIo(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}
