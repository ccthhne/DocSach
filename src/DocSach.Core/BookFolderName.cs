using System.Text;

namespace DocSach.Core;

/// <summary>Turns a book title into a folder name that Windows accepts.</summary>
public static class BookFolderName
{
    // Leaves room for the rest of the path within the classic 260-character limit.
    private const int MaxLength = 80;

    private const string Fallback = "Sách";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string FromTitle(string title)
    {
        var text = new StringBuilder();
        foreach (char c in title.Normalize(NormalizationForm.FormC))
        {
            text.Append(char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? ' ' : c);
        }

        string name = string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > MaxLength)
        {
            // Do not cut a surrogate pair in half.
            name = name[..(char.IsHighSurrogate(name[MaxLength - 1]) ? MaxLength - 1 : MaxLength)];
        }

        // Windows drops dots and spaces at the end. A dot at the start marks the app's own work folders.
        name = name.TrimEnd('.', ' ').TrimStart('.', ' ');
        if (name.Length == 0)
        {
            return Fallback;
        }

        return Reserved.Contains(name.Split('.')[0].TrimEnd()) ? "_" + name : name;
    }

    /// <summary>Adds a number when another book already uses the name.</summary>
    public static string MakeUnique(string name, Func<string, bool> isTaken)
    {
        string candidate = name;
        for (int number = 2; isTaken(candidate); number++)
        {
            candidate = $"{name} ({number})";
        }

        return candidate;
    }

    /// <summary>Whether the folder already carries this name, with or without a number.</summary>
    public static bool Matches(string folder, string name) =>
        folder == name
        || (folder.StartsWith(name + " (", StringComparison.Ordinal)
            && folder.EndsWith(')')
            && int.TryParse(folder.AsSpan(name.Length + 2, folder.Length - name.Length - 3), out _));
}
