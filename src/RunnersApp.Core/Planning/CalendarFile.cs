using System.Globalization;
using System.Text;
using RunnersApp.Core.Formatting;
using RunnersApp.Core.Intervals;

namespace RunnersApp.Core.Planning;

/// <summary>Een geplande loop als afspraak voor de agenda van de telefoon.</summary>
/// <param name="Run">De loop.</param>
/// <param name="EndsAt">Wanneer hij ongeveer klaar is.</param>
/// <param name="Details">Wat er in de afspraak staat, regel voor regel.</param>
public sealed record CalendarEntry(PlannedRun Run, DateTimeOffset EndsAt, IReadOnlyList<string> Details)
{
    public static CalendarEntry For(PlannedRun run, IntervalPlan? plan, string? routeName, double? routeMeters, PaceGuess paces)
    {
        var meters = routeMeters ?? run.Meters;
        return new CalendarEntry(run, run.StartsAt + PlannedRun.Estimate(plan, meters, paces),
        [
            .. new[]
            {
                run.Advice,
                meters is { } distance ? $"{(routeName is null ? "Afstand" : $"Route: {routeName},")} {Dutch.Kilometers(distance, 1)}" : null,
                plan is null ? null : $"Schema: {plan.Name}, {plan.Describe()}",
            }.OfType<string>(),
        ]);
    }
}

/// <summary>Schrijft een iCalendar-bestand (RFC 5545), dat elke agenda kan openen.</summary>
public static class CalendarFile
{
    public const string MediaType = "text/calendar";

    /// <summary>Een regel mag niet langer zijn dan 75 bytes; de rest gaat op een volgende regel met een spatie ervoor.</summary>
    private const int MaxLineBytes = 75;

    /// <param name="entries">De lopen.</param>
    /// <param name="reminder">Zo lang van tevoren geeft de agenda een melding.</param>
    /// <param name="now">Het moment waarop het bestand gemaakt wordt.</param>
    public static string Write(IEnumerable<CalendarEntry> entries, TimeSpan reminder, DateTimeOffset now)
    {
        var output = new StringBuilder();
        Line("BEGIN", "VCALENDAR");
        Line("VERSION", "2.0");
        Line("PRODID", "-//Runners App//NL");
        foreach (var (run, endsAt, details) in entries)
        {
            Line("BEGIN", "VEVENT");

            // Hetzelfde nummer: een loop die nog eens wordt toegevoegd, vervangt de vorige afspraak.
            Line("UID", $"{run.Id}@runners-app");
            Line("DTSTAMP", Time(now));
            Line("DTSTART", Time(run.StartsAt));
            Line("DTEND", Time(endsAt));
            Line("SUMMARY", Text(run.Name));
            if (!string.IsNullOrWhiteSpace(run.Place))
            {
                Line("LOCATION", Text(run.Place));
            }

            if (details.Count > 0)
            {
                Line("DESCRIPTION", Text(string.Join('\n', details)));
            }

            Line("BEGIN", "VALARM");
            Line("ACTION", "DISPLAY");
            Line("DESCRIPTION", Text(run.Name));
            Line("TRIGGER", string.Create(CultureInfo.InvariantCulture, $"-PT{(int)reminder.TotalMinutes}M"));
            Line("END", "VALARM");
            Line("END", "VEVENT");
        }

        Line("END", "VCALENDAR");
        return output.ToString();

        void Line(string name, string value)
        {
            var bytes = 0;
            foreach (var rune in $"{name}:{value}".EnumerateRunes())
            {
                if (bytes + rune.Utf8SequenceLength > MaxLineBytes)
                {
                    output.Append("\r\n ");
                    bytes = 1;
                }

                output.Append(rune);
                bytes += rune.Utf8SequenceLength;
            }

            output.Append("\r\n");
        }
    }

    private static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Text(string text) => text
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace(";", "\\;", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal)
        .ReplaceLineEndings("\\n");
}
