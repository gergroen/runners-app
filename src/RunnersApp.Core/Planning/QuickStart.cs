using RunnersApp.Core.Formatting;

namespace RunnersApp.Core.Planning;

/// <summary>Een moment dat vaak wordt gekozen, om met een tik in te vullen.</summary>
public sealed record QuickStart(string Label, DateTime Start)
{
    private static readonly TimeSpan Morning = TimeSpan.FromHours(8);
    private static readonly TimeSpan Evening = TimeSpan.FromHours(19);

    /// <summary>Zoveel tijd heb je nodig om je om te kleden.</summary>
    private static readonly TimeSpan Notice = TimeSpan.FromMinutes(30);

    /// <param name="now">De klok van de loper.</param>
    public static IReadOnlyList<QuickStart> For(DateTime now)
    {
        var today = now.Date;
        var weekend = today.AddDays(((int)DayOfWeek.Sunday - (int)today.DayOfWeek + 7) % 7);
        IEnumerable<QuickStart> all =
        [
            new("Vanavond", today + Evening),
            new("Morgenochtend", today.AddDays(1) + Morning),
            new("Morgenavond", today.AddDays(1) + Evening),
            new("Zondagochtend", weekend + TimeSpan.FromHours(10)),
        ];

        // Op zaterdag is zondagochtend hetzelfde als morgenochtend.
        return [.. all.Where(q => q.Start - now >= Notice).DistinctBy(q => (q.Start.Date, q.Start.Hour < 12))];
    }

    public string Time => Dutch.Time(new DateTimeOffset(Start, TimeSpan.Zero));
}
