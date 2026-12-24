using System.Globalization;
using DocSach.Core;

namespace DocSach.Core.Tests;

public sealed class SeasonTests
{
    [Theory]
    [InlineData("1985-01-21")] // A month earlier than in China.
    [InlineData("2007-02-17")] // A day earlier than in China.
    [InlineData("2024-02-10")]
    [InlineData("2025-01-29")]
    [InlineData("2026-02-17")]
    [InlineData("2027-02-06")]
    [InlineData("2028-01-26")]
    [InlineData("2029-02-13")]
    [InlineData("2030-02-02")] // A day earlier than in China.
    public void Tet_follows_the_Vietnamese_calendar(string date)
    {
        DateOnly expected = DateOnly.Parse(date, CultureInfo.InvariantCulture);

        Assert.Equal(expected, SeasonCalendar.TetDay(expected.Year));
    }

    [Fact]
    public void Tet_stays_within_a_day_of_the_Chinese_new_year()
    {
        var chinese = new ChineseLunisolarCalendar();
        for (int year = 2000; year <= 2099; year++)
        {
            var expected = DateOnly.FromDateTime(chinese.ToDateTime(year, 1, 1, 0, 0, 0, 0));

            Assert.InRange(expected.DayNumber - SeasonCalendar.TetDay(year).DayNumber, 0, 1);
        }
    }

    [Theory]
    [InlineData("2026-11-30", Season.None)]
    [InlineData("2026-12-01", Season.Christmas)]
    [InlineData("2026-12-31", Season.Christmas)]
    [InlineData("2027-01-01", Season.None)]
    [InlineData("2027-01-29", Season.None)]
    [InlineData("2027-01-30", Season.Tet)] // 23 tháng Chạp
    [InlineData("2027-02-06", Season.Tet)]
    [InlineData("2027-02-15", Season.Tet)]
    [InlineData("2027-02-16", Season.None)]
    public void Decorations_follow_the_date(string date, Season expected) =>
        Assert.Equal(expected, SeasonCalendar.On(DateOnly.Parse(date, CultureInfo.InvariantCulture)));
}
