using System.Text;
using DocSach.Core;

namespace DocSach.Core.Tests;

public class TextFoldTests
{
    [Theory]
    [InlineData("Đất rừng phương Nam", "dat rung", true)]
    [InlineData("Đất rừng phương Nam", "ĐẤT", true)]
    [InlineData("Đất rừng phương Nam", "đát", false)]
    [InlineData("Dat rung", "đất", false)]
    [InlineData("Nguyễn Nhật Ánh", " anh ", true)]
    public void Search_ignores_marks_only_when_the_query_has_none(string text, string query, bool expected)
    {
        Assert.Equal(expected, TextFold.Contains(text, query));
        Assert.Equal(expected, TextFold.Contains(text.Normalize(NormalizationForm.FormD), query));
    }
}
