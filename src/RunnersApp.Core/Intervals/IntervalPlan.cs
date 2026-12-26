using System.Globalization;
using RunnersApp.Core.Formatting;

namespace RunnersApp.Core.Intervals;

public enum BlockKind
{
    WarmUp,
    Fast,
    Recovery,
    CoolDown,
}

public static class BlockKinds
{
    public static string Name(this BlockKind kind) => kind switch
    {
        BlockKind.WarmUp => "Warming-up",
        BlockKind.Fast => "Tempo",
        BlockKind.Recovery => "Herstel",
        _ => "Cooling-down",
    };
}

/// <summary>Een stuk van het schema. Het duurt een vaste tijd of een vaste afstand, nooit allebei.</summary>
/// <param name="Kind">Soort blok.</param>
/// <param name="Duration">Lengte bij een blok op tijd.</param>
/// <param name="Meters">Lengte bij een blok op afstand.</param>
/// <param name="Pace">Doeltempo per kilometer; alleen ter informatie.</param>
public sealed record IntervalBlock(BlockKind Kind, TimeSpan? Duration = null, double? Meters = null, TimeSpan? Pace = null)
{
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(5);
    public const double MinMeters = 50;
    public const double MaxMeters = 50_000;

    public bool IsValid => (Duration, Meters) switch
    {
        ({ } duration, null) => duration >= MinDuration && duration <= MaxDuration,
        (null, { } meters) => meters is >= MinMeters and <= MaxMeters,
        _ => false,
    };

    public string Length => Duration is { } duration ? Dutch.Duration(duration) : Dutch.Meters(Meters ?? 0);
}

/// <summary>Blokken die samen een eigen aantal keer herhaald worden, zoals 4 × (400 m, 1:00 herstel).</summary>
public sealed record IntervalGroup(int Repeats, IReadOnlyList<IntervalBlock> Blocks)
{
    public bool IsValid => Repeats is >= 1 and <= IntervalPlan.MaxRepeats && IntervalPlan.AreValid(Blocks);
}

/// <param name="Block">Het blok dat gelopen wordt.</param>
/// <param name="Round">De herhaling, vanaf 1; 0 bij warming-up en cooling-down.</param>
/// <param name="Group">De blokgroep, vanaf 1; 0 als het schema geen groepen heeft.</param>
/// <param name="Series">De hoeveelste keer alle groepen samen, vanaf 1; 0 als het schema geen groepen heeft.</param>
public sealed record IntervalStep(IntervalBlock Block, int Round, int Group = 0, int Series = 0);

/// <summary>
/// Een intervalschema: warming-up, een aantal keer dezelfde blokken of blokgroepen, cooling-down.
/// Een groep alleen bestaat niet: dat zijn gewoon <see cref="Blocks"/>, zoals in schema's van voor de groepen.
/// </summary>
public sealed record IntervalPlan
{
    public const int MaxRepeats = 99;
    public const int MaxBlocks = 20;
    public const int MaxGroups = 10;

    /// <summary>Herhalingen van herhalingen lopen snel op, en een link van een ander mag de app niet laten vastlopen.</summary>
    public const int MaxSteps = 2_000;

    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public TimeSpan? WarmUp { get; init; }

    /// <summary>Hoe vaak alle blokken gaan, of met groepen: het aantal series.</summary>
    public required int Repeats { get; init; }

    /// <summary>De blokken van een schema zonder groepen.</summary>
    public IReadOnlyList<IntervalBlock> Blocks { get; init; } = [];

    /// <summary>Twee of meer groepen, in plaats van <see cref="Blocks"/>.</summary>
    public IReadOnlyList<IntervalGroup>? Groups { get; init; }

    public TimeSpan? CoolDown { get; init; }

    public bool IsValid =>
        Repeats is >= 1 and <= MaxRepeats
        && (Groups is null
            ? AreValid(Blocks)
            : Groups.Count is >= 2 and <= MaxGroups
                && Blocks is null or { Count: 0 }
                && Groups.All(g => g is { IsValid: true })
                && Repeats * Groups.Sum(g => g.Repeats * g.Blocks.Count) <= MaxSteps)
        && (Edge(BlockKind.WarmUp, WarmUp)?.IsValid ?? true)
        && (Edge(BlockKind.CoolDown, CoolDown)?.IsValid ?? true);

    /// <summary>De totale tijd, of <c>null</c> als er blokken op afstand in zitten.</summary>
    public TimeSpan? TotalTime
    {
        get
        {
            var steps = Steps();
            return steps.All(s => s.Block.Duration is not null)
                ? steps.Aggregate(TimeSpan.Zero, (total, s) => total + s.Block.Duration!.Value)
                : null;
        }
    }

    /// <summary>Alles wat er gelopen wordt, op volgorde.</summary>
    public IReadOnlyList<IntervalStep> Steps()
    {
        var steps = new List<IntervalStep>();
        if (Edge(BlockKind.WarmUp, WarmUp) is { } warmUp)
        {
            steps.Add(new(warmUp, 0));
        }

        for (var time = 1; time <= Repeats; time++)
        {
            steps.AddRange(Groups is null
                ? Blocks.Select(b => new IntervalStep(b, time))
                : Groups.Index().SelectMany(g => Enumerable.Range(1, g.Item.Repeats)
                    .SelectMany(round => g.Item.Blocks.Select(b => new IntervalStep(b, round, g.Index + 1, time)))));
        }

        if (Edge(BlockKind.CoolDown, CoolDown) is { } coolDown)
        {
            steps.Add(new(coolDown, 0));
        }

        return steps;
    }

    /// <summary>
    /// Waar een blok in het schema zit, bijvoorbeeld: Serie 1 van 3 · groep 2 van 2 · ronde 1 van 4.
    /// Wat maar een keer gaat, blijft weg; is er dan niets over, dan is het <c>null</c>.
    /// </summary>
    public string? Place(IntervalStep step)
    {
        IEnumerable<string?> parts = Groups is not null && step.Group > 0
            ? [Part("serie", step.Series, Repeats), Part("groep", step.Group, Groups.Count), Part("ronde", step.Round, Groups[step.Group - 1].Repeats)]
            : [Part("ronde", step.Round, Repeats)];
        var place = string.Join(" · ", parts.Where(p => p is not null));
        return place.Length == 0 ? null : char.ToUpperInvariant(place[0]) + place[1..];

        static string? Part(string name, int number, int total) =>
            number > 0 && total > 1 ? string.Create(CultureInfo.InvariantCulture, $"{name} {number} van {total}") : null;
    }

    /// <summary>
    /// Bijvoorbeeld: warming-up 10:00 · 6 × (tempo 400 m op 4:30 /km, herstel 1:30) · cooling-down 5:00.
    /// Met groepen: 3 × (4 × (tempo 400 m, herstel 1:00), herstel 3:00).
    /// </summary>
    public string Describe()
    {
        var blocks = Groups is null
            ? Times(1, Blocks.Select(Text))
            : string.Join(Repeats == 1 ? " · " : ", ", Groups.Select(g => Times(g.Repeats, g.Blocks.Select(Text))));
        IEnumerable<string?> parts =
        [
            Edge(BlockKind.WarmUp, WarmUp) is { } warmUp ? Text(warmUp) : null,
            Times(Repeats, [blocks]),
            Edge(BlockKind.CoolDown, CoolDown) is { } coolDown ? Text(coolDown) : null,
        ];
        return string.Join(" · ", parts.Where(p => p is not null));
    }

    internal static bool AreValid(IReadOnlyList<IntervalBlock>? blocks) =>
        blocks is { Count: >= 1 and <= MaxBlocks } && blocks.All(b => b is { IsValid: true });

    private static string Times(int repeats, IEnumerable<string> parts)
    {
        var text = string.Join(", ", parts);
        return repeats == 1 ? text : string.Create(CultureInfo.InvariantCulture, $"{repeats} × ({text})");
    }

    private static IntervalBlock? Edge(BlockKind kind, TimeSpan? duration) =>
        duration is { } value ? new IntervalBlock(kind, value) : null;

    private static string Text(IntervalBlock block) =>
        $"{block.Kind.Name().ToLowerInvariant()} {block.Length}{(block.Pace is null ? "" : $" op {Dutch.Pace(block.Pace)}")}";
}
