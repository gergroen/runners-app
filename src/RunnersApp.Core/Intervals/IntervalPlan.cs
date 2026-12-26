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

/// <param name="Block">Het blok dat gelopen wordt.</param>
/// <param name="Round">De herhaling, vanaf 1; 0 bij warming-up en cooling-down.</param>
public sealed record IntervalStep(IntervalBlock Block, int Round);

/// <summary>Een intervalschema: warming-up, een aantal keer dezelfde blokken, cooling-down.</summary>
public sealed record IntervalPlan
{
    public const int MaxRepeats = 99;
    public const int MaxBlocks = 20;

    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public TimeSpan? WarmUp { get; init; }

    public required int Repeats { get; init; }

    public required IReadOnlyList<IntervalBlock> Blocks { get; init; }

    public TimeSpan? CoolDown { get; init; }

    public bool IsValid =>
        Repeats is >= 1 and <= MaxRepeats
        && Blocks is { Count: >= 1 and <= MaxBlocks }
        && Blocks.All(b => b is { IsValid: true })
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

        for (var round = 1; round <= Repeats; round++)
        {
            steps.AddRange(Blocks.Select(b => new IntervalStep(b, round)));
        }

        if (Edge(BlockKind.CoolDown, CoolDown) is { } coolDown)
        {
            steps.Add(new(coolDown, 0));
        }

        return steps;
    }

    /// <summary>Bijvoorbeeld: warming-up 10:00 · 6 × (tempo 400 m op 4:30 /km, herstel 1:30) · cooling-down 5:00.</summary>
    public string Describe()
    {
        var blocks = string.Join(", ", Blocks.Select(Text));
        IEnumerable<string?> parts =
        [
            Edge(BlockKind.WarmUp, WarmUp) is { } warmUp ? Text(warmUp) : null,
            Repeats == 1 ? blocks : string.Create(CultureInfo.InvariantCulture, $"{Repeats} × ({blocks})"),
            Edge(BlockKind.CoolDown, CoolDown) is { } coolDown ? Text(coolDown) : null,
        ];
        return string.Join(" · ", parts.Where(p => p is not null));
    }

    private static IntervalBlock? Edge(BlockKind kind, TimeSpan? duration) =>
        duration is { } value ? new IntervalBlock(kind, value) : null;

    private static string Text(IntervalBlock block) =>
        $"{block.Kind.Name().ToLowerInvariant()} {block.Length}{(block.Pace is null ? "" : $" op {Dutch.Pace(block.Pace)}")}";
}
