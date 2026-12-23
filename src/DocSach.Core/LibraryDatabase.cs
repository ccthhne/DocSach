using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DocSach.Core;

/// <summary>SQLite storage for books, reading positions, annotations and settings.</summary>
public sealed class LibraryDatabase
{
    private const int SchemaVersion = 2;

    private const string CreateSchema = """
        CREATE TABLE books (
            id TEXT PRIMARY KEY,
            folder TEXT NOT NULL,
            title TEXT NOT NULL,
            author TEXT NOT NULL,
            original_file_name TEXT NOT NULL,
            sha256 TEXT NOT NULL UNIQUE,
            added_at TEXT NOT NULL,
            last_opened_at TEXT,
            position TEXT,
            progress REAL NOT NULL DEFAULT 0
        );
        CREATE TABLE annotations (
            id TEXT PRIMARY KEY,
            book_id TEXT NOT NULL REFERENCES books(id) ON DELETE CASCADE,
            kind TEXT NOT NULL,
            anchor TEXT NOT NULL,
            label TEXT NOT NULL,
            text TEXT NOT NULL,
            note TEXT NOT NULL,
            color TEXT NOT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX annotations_by_book ON annotations(book_id);
        CREATE TABLE settings (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        PRAGMA user_version = 2;
        """;

    // Version 1 named every folder after the book's id.
    private const string UpgradeFromVersion1 = """
        ALTER TABLE books ADD COLUMN folder TEXT NOT NULL DEFAULT '';
        UPDATE books SET folder = id;
        PRAGMA user_version = 2;
        """;

    private readonly string _connectionString;

    public LibraryDatabase(string databaseFile)
    {
        // Pooling is off so that the file is never held open after the app is done with it.
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();
    }

    /// <exception cref="UserFacingException">The database is damaged or was written by a newer app.</exception>
    public void Initialize()
    {
        try
        {
            using SqliteConnection connection = Open();
            long version = (long)Command(connection, "PRAGMA user_version").ExecuteScalar()!;
            if (version > SchemaVersion)
            {
                throw new UserFacingException(
                    "Dữ liệu này được tạo bởi phiên bản Đọc Sách mới hơn. Hãy dùng phiên bản mới để mở.");
            }

            if (version == SchemaVersion)
            {
                return;
            }

            using SqliteTransaction transaction = connection.BeginTransaction();
            Command(connection, version == 0 ? CreateSchema : UpgradeFromVersion1).ExecuteNonQuery();
            transaction.Commit();
        }
        catch (SqliteException error)
        {
            throw new UserFacingException(
                "Không mở được cơ sở dữ liệu của thư viện. Tệp data\\library.db có thể bị hỏng hoặc đang được sử dụng. " +
                "Ứng dụng không thay đổi tệp này.",
                error);
        }
    }

    public IReadOnlyList<Book> GetBooks() => Query("SELECT * FROM books", ReadBook);

    public Book? FindBook(string id) =>
        Query("SELECT * FROM books WHERE id = $id", ReadBook, ("$id", id)).FirstOrDefault();

    public Book? FindBookByHash(string sha256) =>
        Query("SELECT * FROM books WHERE sha256 = $hash", ReadBook, ("$hash", sha256)).FirstOrDefault();

    public void InsertBook(Book book) => Execute(
        """
        INSERT INTO books (id, folder, title, author, original_file_name, sha256, added_at, last_opened_at, position, progress)
        VALUES ($id, $folder, $title, $author, $file, $hash, $added, $opened, $position, $progress)
        """,
        ("$id", book.Id),
        ("$folder", book.Folder),
        ("$title", book.Title),
        ("$author", book.Author),
        ("$file", book.OriginalFileName),
        ("$hash", book.Sha256),
        ("$added", Text(book.AddedAt)),
        ("$opened", book.LastOpenedAt is { } opened ? Text(opened) : null),
        ("$position", book.Position),
        ("$progress", book.Progress));

    public void UpdateBookDetails(string id, string title, string author) => Execute(
        "UPDATE books SET title = $title, author = $author WHERE id = $id",
        ("$id", id), ("$title", title), ("$author", author));

    public void UpdateBookFolder(string id, string folder) => Execute(
        "UPDATE books SET folder = $folder WHERE id = $id", ("$id", id), ("$folder", folder));

    public void MarkOpened(string id, DateTimeOffset openedAt) => Execute(
        "UPDATE books SET last_opened_at = $opened WHERE id = $id",
        ("$id", id), ("$opened", Text(openedAt)));

    public void SavePosition(string id, string position, double progress) => Execute(
        "UPDATE books SET position = $position, progress = $progress WHERE id = $id",
        ("$id", id), ("$position", position), ("$progress", Math.Clamp(progress, 0, 1)));

    public void DeleteBook(string id) => Execute("DELETE FROM books WHERE id = $id", ("$id", id));

    public IReadOnlyList<Annotation> GetAnnotations(string bookId) =>
        Query("SELECT * FROM annotations WHERE book_id = $book ORDER BY created_at", ReadAnnotation, ("$book", bookId));

    public void InsertAnnotation(string bookId, Annotation annotation) => Execute(
        """
        INSERT INTO annotations (id, book_id, kind, anchor, label, text, note, color, created_at, updated_at)
        VALUES ($id, $book, $kind, $anchor, $label, $text, $note, $color, $created, $updated)
        """,
        ("$id", annotation.Id),
        ("$book", bookId),
        ("$kind", annotation.Kind),
        ("$anchor", annotation.Anchor),
        ("$label", annotation.Label),
        ("$text", annotation.Text),
        ("$note", annotation.Note),
        ("$color", annotation.Color),
        ("$created", Text(annotation.CreatedAt)),
        ("$updated", Text(annotation.UpdatedAt)));

    /// <returns>False when the annotation does not belong to the book.</returns>
    public bool UpdateAnnotation(string bookId, string id, string note, string color, DateTimeOffset updatedAt) => Execute(
        "UPDATE annotations SET note = $note, color = $color, updated_at = $updated WHERE id = $id AND book_id = $book",
        ("$id", id), ("$book", bookId), ("$note", note), ("$color", color), ("$updated", Text(updatedAt))) == 1;

    public void DeleteAnnotation(string bookId, string id) => Execute(
        "DELETE FROM annotations WHERE id = $id AND book_id = $book", ("$id", id), ("$book", bookId));

    public string? GetSetting(string key) =>
        Query("SELECT value FROM settings WHERE key = $key", reader => reader.GetString(0), ("$key", key)).FirstOrDefault();

    public void SetSetting(string key, string value) => Execute(
        "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
        ("$key", key), ("$value", value));

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private int Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        try
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = Command(connection, sql, parameters);
            return command.ExecuteNonQuery();
        }
        catch (SqliteException error)
        {
            throw new UserFacingException("Không lưu được vào cơ sở dữ liệu. Hãy kiểm tra dung lượng và quyền ghi của ổ đĩa.", error);
        }
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        try
        {
            using SqliteConnection connection = Open();
            using SqliteCommand command = Command(connection, sql, parameters);
            using SqliteDataReader reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read())
            {
                rows.Add(read(reader));
            }

            return rows;
        }
        catch (SqliteException error)
        {
            throw new UserFacingException("Không đọc được cơ sở dữ liệu của thư viện.", error);
        }
    }

    private static Book ReadBook(SqliteDataReader reader) => new()
    {
        Id = String(reader, "id"),
        Folder = String(reader, "folder"),
        Title = String(reader, "title"),
        Author = String(reader, "author"),
        OriginalFileName = String(reader, "original_file_name"),
        Sha256 = String(reader, "sha256"),
        AddedAt = Date(String(reader, "added_at")),
        LastOpenedAt = NullableString(reader, "last_opened_at") is { } opened ? Date(opened) : null,
        Position = NullableString(reader, "position"),
        Progress = reader.GetDouble(reader.GetOrdinal("progress")),
    };

    private static Annotation ReadAnnotation(SqliteDataReader reader) => new()
    {
        Id = String(reader, "id"),
        Kind = String(reader, "kind"),
        Anchor = String(reader, "anchor"),
        Label = String(reader, "label"),
        Text = String(reader, "text"),
        Note = String(reader, "note"),
        Color = String(reader, "color"),
        CreatedAt = Date(String(reader, "created_at")),
        UpdatedAt = Date(String(reader, "updated_at")),
    };

    private static string String(SqliteDataReader reader, string column) => reader.GetString(reader.GetOrdinal(column));

    private static string? NullableString(SqliteDataReader reader, string column)
    {
        int ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static string Text(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Date(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);
}
