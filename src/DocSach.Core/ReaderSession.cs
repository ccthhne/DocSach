using System.Text.Json;

namespace DocSach.Core;

/// <summary>
/// Handles the requests that the reader page sends for one open book. Each request is a JSON object
/// with an id, a method and params; each reply carries the same id and either a result or an error.
/// </summary>
public sealed class ReaderSession(LibraryDatabase database, Book book, string bookUrl)
{
    public const string ReaderSettingsKey = "reader";
    public const string ThemeKey = "theme";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The page asked to return to the library.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The user switched between the Light and Dark themes inside the reader.</summary>
    public event EventHandler<string>? ThemeChanged;

    /// <summary>The user chose to open a web link from the book in their own browser.</summary>
    public event EventHandler<Uri>? LinkRequested;

    public string Handle(string request)
    {
        int id = 0;
        try
        {
            using JsonDocument document = JsonDocument.Parse(request);
            JsonElement root = document.RootElement;
            id = root.GetProperty("id").GetInt32();
            object? result = Dispatch(root.GetProperty("method").GetString(), root.GetProperty("params"));
            return JsonSerializer.Serialize(new { id, result }, Json);
        }
        catch (Exception error)
        {
            return JsonSerializer.Serialize(new { id, error = ErrorText.Describe(error) }, Json);
        }
    }

    private object? Dispatch(string? method, JsonElement args)
    {
        switch (method)
        {
            case "open":
                return Open();
            case "savePosition":
                database.SavePosition(book.Id, Text(args, "position"), args.GetProperty("progress").GetDouble());
                return null;
            case "addAnnotation":
                return AddAnnotation(args);
            case "updateAnnotation":
                if (!database.UpdateAnnotation(book.Id, Text(args, "id"), Text(args, "note"), Text(args, "color"), DateTimeOffset.UtcNow))
                {
                    throw new UserFacingException("Không tìm thấy ghi chú cần sửa.");
                }

                return null;
            case "deleteAnnotation":
                database.DeleteAnnotation(book.Id, Text(args, "id"));
                return null;
            case "saveSettings":
                database.SetSetting(ReaderSettingsKey, args.GetProperty("settings").GetRawText());
                return null;
            case "setTheme":
                string theme = Text(args, "theme") == "dark" ? "dark" : "light";
                database.SetSetting(ThemeKey, theme);
                ThemeChanged?.Invoke(this, theme);
                return null;
            case "openLink":
                // Only real web addresses may leave the app, and only after the user clicks.
                if (Uri.TryCreate(Text(args, "url"), UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https")
                {
                    LinkRequested?.Invoke(this, uri!);
                }

                return null;
            case "close":
                CloseRequested?.Invoke(this, EventArgs.Empty);
                return null;
            default:
                throw new InvalidOperationException("Unknown method: " + method);
        }
    }

    private object Open()
    {
        database.MarkOpened(book.Id, DateTimeOffset.UtcNow);
        Book current = database.FindBook(book.Id) ?? book;
        return new
        {
            url = bookUrl,
            current.Title,
            current.Author,
            current.Position,
            annotations = database.GetAnnotations(book.Id),
            settings = database.GetSetting(ReaderSettingsKey) is { } settings
                ? JsonSerializer.Deserialize<JsonElement>(settings)
                : (JsonElement?)null,
            theme = database.GetSetting(ThemeKey) ?? "light",
        };
    }

    private Annotation AddAnnotation(JsonElement args)
    {
        string kind = Text(args, "kind");
        string anchor = Text(args, "anchor");
        if (!AnnotationKinds.IsValid(kind) || anchor.Length == 0)
        {
            throw new InvalidOperationException("Invalid annotation.");
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        var annotation = new Annotation
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = kind,
            Anchor = anchor,
            Label = Text(args, "label"),
            Text = Text(args, "text"),
            Note = Text(args, "note"),
            Color = Text(args, "color"),
            CreatedAt = now,
            UpdatedAt = now,
        };
        database.InsertAnnotation(book.Id, annotation);
        return annotation;
    }

    private static string Text(JsonElement args, string name) =>
        args.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
