using System.Globalization;
using System.Text;

namespace DocSach.Core;

/// <summary>Vietnamese-friendly text matching: "sach" finds "Sách", while "sách" only finds "sách".</summary>
public static class TextFold
{
    public static bool Contains(string text, string query)
    {
        string needle = Fold(query.Trim(), keepMarks: true);
        bool keepMarks = needle != Fold(needle, keepMarks: false);
        return Fold(text, keepMarks).Contains(needle, StringComparison.Ordinal);
    }

    private static string Fold(string text, bool keepMarks)
    {
        string lower = text.ToLowerInvariant();
        if (keepMarks)
        {
            return lower.Normalize(NormalizationForm.FormC);
        }

        var result = new StringBuilder(lower.Length);
        foreach (char c in lower.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                result.Append(c == 'đ' ? 'd' : c);
            }
        }

        return result.ToString();
    }
}
