using System.Globalization;
using System.Text.RegularExpressions;

namespace RunnersApp.Core.Formatting;

/// <summary>
/// Nederlandse notatie zonder ICU-gegevens: de app draait met InvariantGlobalization, wat de
/// download kleiner maakt en op elk apparaat dezelfde tekst oplevert.
/// </summary>
public static partial class Dutch
{
    private static readonly string[] Months =
        ["januari", "februari", "maart", "april", "mei", "juni", "juli", "augustus", "september", "oktober", "november", "december"];

    private static readonly string[] ShortMonths =
        ["jan", "feb", "mrt", "apr", "mei", "jun", "jul", "aug", "sep", "okt", "nov", "dec"];

    private static readonly string[] Days = ["zo", "ma", "di", "wo", "do", "vr", "za"];

    private static readonly NumberFormatInfo Numbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
    };

    public static string Kilometers(double meters, int decimals = 2) =>
        $"{KilometerValue(meters, decimals)} km";

    public static string KilometerValue(double meters, int decimals = 2)
    {
        // Afkappen, niet afronden: 9.996 meter is nog geen 10 kilometer.
        var factor = Math.Pow(10, decimals);
        var value = Math.Floor((meters / 1000 * factor) + 1e-6) / factor;
        return value.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), Numbers);
    }

    public static string Meters(double meters) => $"{Math.Round(meters).ToString("N0", Numbers)} m";

    // Plus nul maakt van -0 een gewone 0.
    public static string Number(double value, int decimals = 0) =>
        (Math.Round(value, decimals) + 0.0).ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), Numbers);

    /// <summary>Bijvoorbeeld 1 route of 3 routes.</summary>
    public static string Count(int count, string one, string many) => $"{Number(count)} {(count == 1 ? one : many)}";

    public static string Duration(TimeSpan duration)
    {
        var total = (long)Math.Floor(duration.TotalSeconds);
        return total >= 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{total / 60}:{total % 60:00}");
    }

    // Afkappen, net als de tijd: op precies 1 km horen tijd en tempo gelijk te zijn. De milliseconde
    // vangt rekenruis op (5:32 dat als 331,9999 binnenkomt).
    public static string Pace(TimeSpan? pace) =>
        pace is { } p && p < TimeSpan.FromHours(1) ? $"{Duration(p + TimeSpan.FromMilliseconds(1))} /km" : "–";

    public static string Date(DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"{Days[(int)date.DayOfWeek]} {date.Day} {ShortMonths[date.Month - 1]} {date.Year}");

    /// <summary>Een datum in een lijst: het jaar staat er alleen bij als het een ander jaar is dan nu.</summary>
    public static string Date(DateOnly date, DateOnly today) =>
        date.Year == today.Year ? $"{Days[(int)date.DayOfWeek]} {DayMonth(date)}" : Date(date);

    public static string DateTime(DateTimeOffset time) =>
        string.Create(CultureInfo.InvariantCulture, $"{Date(DateOnly.FromDateTime(time.DateTime))}, {Time(time)}");

    public static string Time(DateTimeOffset time) => string.Create(CultureInfo.InvariantCulture, $"{time.Hour:00}:{time.Minute:00}");

    /// <summary>Hoe lang het nog duurt tot een dag, bijvoorbeeld morgen of over 3 dagen.</summary>
    public static string DaysAway(DateOnly date, DateOnly today) => (date.DayNumber - today.DayNumber) switch
    {
        < 0 => "geweest",
        0 => "vandaag",
        1 => "morgen",
        var days => $"over {Number(days)} dagen",
    };

    public static string DayMonth(DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"{date.Day} {ShortMonths[date.Month - 1]}");

    public static string Month(DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"{Months[date.Month - 1]} {date.Year}");

    public static string ShortMonth(DateOnly date) => ShortMonths[date.Month - 1];

    public static int WeekNumber(DateOnly date) => ISOWeek.GetWeekOfYear(date.ToDateTime(TimeOnly.MinValue));

    /// <summary>Naam voor een loop die er zelf geen heeft.</summary>
    public static string RunName(DateTimeOffset start) => start.Hour switch
    {
        < 6 => "Nachtloop",
        < 12 => "Ochtendloop",
        < 18 => "Middagloop",
        _ => "Avondloop",
    };

    /// <summary>Leest een getal met een komma of een punt als decimaalteken.</summary>
    public static bool TryParseNumber(string? text, out double value) =>
        double.TryParse(
            text?.Trim().Replace(',', '.'),
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value);

    /// <summary>Leest een tempo per kilometer. Buiten 2:00 tot 20:00 is het een tikfout.</summary>
    public static bool TryParsePace(string? text, out TimeSpan pace) =>
        TryParseDuration(text, out pace) && pace >= TimeSpan.FromMinutes(2) && pace <= TimeSpan.FromMinutes(20);

    /// <summary>
    /// Schrijft een ingevulde tijd voluit: 10 wordt 10:00, en 1.30 of 1,30 wordt 1:30. Op het cijferbord van een
    /// telefoon zit geen dubbele punt. Wat geen tijd is, blijft zoals het is.
    /// </summary>
    public static string? CompleteDuration(string? text) =>
        TypedDuration().IsMatch(text ?? "") && TryParseDuration(text!.Replace(',', ':').Replace('.', ':'), out var duration)
            ? Duration(duration)
            : text;

    /// <summary>Leest <c>u:mm:ss</c>, <c>mm:ss</c> of een heel aantal minuten.</summary>
    public static bool TryParseDuration(string? text, out TimeSpan duration)
    {
        duration = default;
        var parts = (text ?? string.Empty).Trim().Split(':');
        if (parts.Length > 3)
        {
            return false;
        }

        var numbers = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is 0 or > 4
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])
                || (i > 0 && numbers[i] > 59))
            {
                return false;
            }
        }

        duration = numbers switch
        {
            [var minutes] => TimeSpan.FromMinutes(minutes),
            [var minutes, var seconds] => new TimeSpan(0, minutes, seconds),
            [var hours, var minutes, var seconds] => new TimeSpan(hours, minutes, seconds),
            _ => default,
        };
        return duration > TimeSpan.Zero;
    }

    // Achter een punt of komma staan altijd twee cijfers: 1,5 kan ook anderhalve minuut zijn.
    [GeneratedRegex(@"^\s*\d{1,4}([:.,]\d{2}){0,2}\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TypedDuration();
}
