namespace DocSach.Core;

public sealed record Book
{
    public required string Id { get; init; }
    /// <summary>Name of the book's folder inside <c>data\books</c>, taken from its title.</summary>
    public required string Folder { get; init; }
    public required string Title { get; init; }
    public string Author { get; init; } = "";
    public required string OriginalFileName { get; init; }
    public required string Sha256 { get; init; }
    public required DateTimeOffset AddedAt { get; init; }
    public DateTimeOffset? LastOpenedAt { get; init; }

    /// <summary>Reader-specific JSON describing where to reopen the book.</summary>
    public string? Position { get; init; }

    /// <summary>Fraction read, from 0 to 1.</summary>
    public double Progress { get; init; }
}

public static class AnnotationKinds
{
    public const string Bookmark = "bookmark";
    public const string Highlight = "highlight";
    public const string Note = "note";

    public static bool IsValid(string? kind) => kind is Bookmark or Highlight or Note;
}

/// <summary>A bookmark, a highlight (optionally with a note), or a note attached to a position.</summary>
public sealed record Annotation
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "";

    /// <summary>An EPUB CFI: the exact place in the book.</summary>
    public string Anchor { get; init; } = "";

    /// <summary>Chapter name or page label, shown in the review list.</summary>
    public string Label { get; init; } = "";

    /// <summary>The highlighted text.</summary>
    public string Text { get; init; } = "";
    public string Note { get; init; } = "";
    public string Color { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>What the reading engine found when it opened a book copy.</summary>
public sealed record BookInspection(string? Title, string? Author, byte[]? CoverJpeg);

/// <summary>Opens a copied book with the real reading engine and extracts its details.</summary>
public interface IBookInspector
{
    /// <exception cref="UserFacingException">The book cannot be opened.</exception>
    Task<BookInspection> InspectAsync(string filePath, CancellationToken cancellationToken);
}
