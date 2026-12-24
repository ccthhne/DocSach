namespace DocSach.Core;

public enum Season
{
    None,
    Christmas,
    Tet,
}

/// <summary>Decides which holiday the library is decorated for.</summary>
public static class SeasonCalendar
{
    // Vietnam's own calendar uses UTC+7. China's uses UTC+8, so in some years the two New Years differ.
    private const double TimeZone = 7.0 / 24;
    private const double DaysPerLunarMonth = 29.530588853;

    // Midnight UTC of day 0 in DateOnly.DayNumber, as a Julian date.
    private const double DayNumberEpoch = 1721425.5;

    public static Season On(DateOnly date)
    {
        if (date.Month == 12)
        {
            return Season.Christmas;
        }

        (DateOnly newYear, DateOnly lastMonth) = LunarNewYear(date.Year);
        // From the Kitchen Gods' day, the 23rd of the last month, to the 10th of the first month.
        return date >= lastMonth.AddDays(22) && date <= newYear.AddDays(9) ? Season.Tet : Season.None;
    }

    /// <summary>Applies the user's choice: a fixed holiday, "off", or by default whatever the date calls for.</summary>
    public static Season Choose(string? choice, DateOnly today) => choice switch
    {
        "christmas" => Season.Christmas,
        "tet" => Season.Tet,
        "off" => Season.None,
        _ => On(today),
    };

    /// <summary>The first day of the Vietnamese lunar year that begins in the given year.</summary>
    public static DateOnly TetDay(int year) => LunarNewYear(year).NewYear;

    private static (DateOnly NewYear, DateOnly LastMonth) LunarNewYear(int year)
    {
        // The 11th lunar month always contains the winter solstice, and New Year normally starts two months later.
        int eleventh = MonthWithSolstice(year - 1);
        int newYear = eleventh + 2;
        if (MonthWithSolstice(year) - eleventh == 13)
        {
            // A year of 13 months repeats the first month in which the sun enters no new sign.
            int leap = eleventh + 1;
            while (SunSign(MonthStart(leap)) != SunSign(MonthStart(leap + 1)))
            {
                leap++;
            }

            if (leap <= newYear)
            {
                newYear++;
            }
        }

        return (DateOnly.FromDayNumber(MonthStart(newYear)), DateOnly.FromDayNumber(MonthStart(newYear - 1)));
    }

    private static int MonthWithSolstice(int year)
    {
        int endOfYear = new DateOnly(year, 12, 31).DayNumber;
        int month = (int)Math.Floor((endOfYear + DayNumberEpoch - 2415021.077) / DaysPerLunarMonth) + 1;
        while (MonthStart(month) > endOfYear)
        {
            month--;
        }

        // Sign 9 starts at the solstice. A month that already starts in it began after the solstice.
        return SunSign(MonthStart(month)) >= 9 ? month - 1 : month;
    }

    /// <summary>The day of the new moon, counted in lunar months from January 1900 (Meeus, Astronomical Algorithms).</summary>
    private static int MonthStart(int month)
    {
        double t = month / 1236.85;
        double newMoon = 2415020.75933 + (29.53058868 * month) + (0.0001178 * t * t) - (0.000000155 * t * t * t)
            + (0.00033 * Sin(166.56 + (132.87 * t) - (0.009173 * t * t)));
        double sun = 359.2242 + (29.10535608 * month) - (0.0000333 * t * t) - (0.00000347 * t * t * t);
        double moon = 306.0253 + (385.81691806 * month) + (0.0107306 * t * t) + (0.00001236 * t * t * t);
        double node = 21.2964 + (390.67050646 * month) - (0.0016528 * t * t) - (0.00000239 * t * t * t);
        double correction = ((0.1734 - (0.000393 * t)) * Sin(sun)) + (0.0021 * Sin(2 * sun))
            - (0.4068 * Sin(moon)) + (0.0161 * Sin(2 * moon)) - (0.0004 * Sin(3 * moon))
            + (0.0104 * Sin(2 * node)) - (0.0051 * Sin(sun + moon)) - (0.0074 * Sin(sun - moon))
            + (0.0004 * Sin((2 * node) + sun)) - (0.0004 * Sin((2 * node) - sun)) - (0.0006 * Sin((2 * node) + moon))
            + (0.0010 * Sin((2 * node) - moon)) + (0.0005 * Sin((2 * moon) + sun));
        double clockDrift = -0.000278 + (0.000265 * t) + (0.000262 * t * t);
        return (int)Math.Floor(newMoon + correction - clockDrift + TimeZone - DayNumberEpoch);
    }

    /// <summary>Which twelfth of its yearly path the sun is in when the day starts. The spring equinox starts sign 0.</summary>
    private static int SunSign(int day)
    {
        double t = (day + DayNumberEpoch - TimeZone - 2451545.0) / 36525;
        double anomaly = 357.52910 + (35999.05030 * t) - (0.0001559 * t * t);
        double longitude = 280.46645 + (36000.76983 * t) + (0.0003032 * t * t)
            + ((1.914600 - (0.004817 * t)) * Sin(anomaly)) + ((0.019993 - (0.000101 * t)) * Sin(2 * anomaly))
            + (0.000290 * Sin(3 * anomaly));
        return (int)Math.Floor((longitude - (360 * Math.Floor(longitude / 360))) / 30);
    }

    private static double Sin(double degrees) => Math.Sin(degrees * Math.PI / 180);
}
