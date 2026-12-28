namespace RunnersApp.Core.Intervals;

/// <summary>Een voorbeeld om mee te beginnen: de loper bewaart het als eigen schema en kan het aanpassen.</summary>
/// <param name="Key">Kenmerk in het adres.</param>
/// <param name="For">Voor wie of waarvoor het is.</param>
/// <param name="Plan">Het schema zelf.</param>
public sealed record PlanTemplate(string Key, string For, IntervalPlan Plan)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public static IReadOnlyList<PlanTemplate> All { get; } =
    [
        new("beginnen", "Net begonnen: hardlopen en wandelen om en om.", Timed("Hardlopen en wandelen", 5, 8, Fast(1), Easy(1.5), 5)),
        new("minuten", "Een eerste keer sneller lopen, voor wie een halfuur kan hardlopen.", Timed("10 × 1 minuut", 10, 10, Fast(1), Easy(1), 5)),
        new("piramide", "Afwisseling: de tempo's worden eerst langer en dan weer korter.", Create("Piramide", 10, 1, [Fast(1), Easy(1), Fast(2), Easy(1.5), Fast(3), Easy(2), Fast(2), Easy(1.5), Fast(1), Easy(1)], 5)),
        new("400", "Snelheid, op de baan of een vlak stuk weg.", Create("8 × 400 meter", 10, 8, [Meters(400), Easy(1.5)], 5)),
        new("1000", "Voor een snellere 5 of 10 kilometer.", Create("5 × 1 kilometer", 15, 5, [Meters(1_000), Easy(2)], 10)),
        new("tempoblok", "Lang achter elkaar stevig doorlopen, voor 10 kilometer en verder.", Timed("2 × 10 minuten", 10, 2, Fast(10), Easy(3), 10)),
        new("series", "Twee series van korte tempo's, met langer herstel ertussen.", new IntervalPlan
        {
            Id = Guid.Empty,
            Name = "2 × 6 × 200 meter",
            WarmUp = 10 * Minute,
            Repeats = 2,
            Groups = [new(6, [Meters(200), Easy(1)]), new(1, [Easy(3)])],
            CoolDown = 5 * Minute,
        }),
    ];

    public static PlanTemplate? Find(string? key) => All.FirstOrDefault(t => t.Key == key);

    internal static IntervalPlan Timed(string name, double warmUp, int repeats, IntervalBlock fast, IntervalBlock easy, double coolDown) =>
        Create(name, warmUp, repeats, [fast, easy], coolDown);

    internal static IntervalBlock Fast(double minutes) => new(BlockKind.Fast, minutes * Minute);

    internal static IntervalBlock Easy(double minutes) => new(BlockKind.Recovery, minutes * Minute);

    private static IntervalBlock Meters(double meters) => new(BlockKind.Fast, Meters: meters);

    private static IntervalPlan Create(string name, double warmUp, int repeats, IReadOnlyList<IntervalBlock> blocks, double coolDown) => new()
    {
        Id = Guid.Empty,
        Name = name,
        WarmUp = warmUp * Minute,
        Repeats = repeats,
        Blocks = blocks,
        CoolDown = coolDown * Minute,
    };
}
