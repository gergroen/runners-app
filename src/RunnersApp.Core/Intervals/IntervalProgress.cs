using RunnersApp.Core.Activities;

namespace RunnersApp.Core.Intervals;

/// <summary>Waar de loper in het schema is. Gaat mee in het concept van een opname, zodat een herstart verdergaat.</summary>
/// <param name="Plan">Het schema zoals het bij de start was.</param>
/// <param name="Index">Het huidige blok in <see cref="IntervalPlan.Steps"/>.</param>
/// <param name="StartedAt">Looptijd (zonder pauzes) waarop dit blok begon.</param>
/// <param name="StartMeters">Afstand waarop dit blok begon.</param>
/// <param name="Results">Hoe de blokken gingen die al gelopen zijn.</param>
public sealed record IntervalState(IntervalPlan Plan, int Index, TimeSpan StartedAt, double StartMeters, IReadOnlyList<BlockResult>? Results = null);

/// <summary>
/// Loopt mee door een schema op looptijd en gelopen afstand. Kent zelf geen klok: pauzes tellen dus
/// vanzelf niet mee.
/// </summary>
public sealed class IntervalProgress(IntervalState state)
{
    private const double MinPaceMeters = 30;

    /// <summary>Een blok dat net begonnen is, is nog geen resultaat.</summary>
    private static readonly TimeSpan MinResultTime = TimeSpan.FromSeconds(5);

    private readonly IReadOnlyList<IntervalStep> _steps = state.Plan.Steps();

    /// <summary>Looptijd waarop de loper inhaakte; wat het blok daarvoor al liep, telt niet voor zijn tempo.</summary>
    private TimeSpan _joinedAt;

    public IntervalProgress(IntervalPlan plan)
        : this(new IntervalState(plan, 0, TimeSpan.Zero, 0))
    {
    }

    /// <summary>Haakt in op een schema dat al loopt, zoals dat van een groep. Alleen voor blokken op tijd.</summary>
    /// <param name="plan">Het schema.</param>
    /// <param name="position">Hoe lang het schema al loopt.</param>
    /// <param name="active">Looptijd van deze loper.</param>
    /// <param name="meters">Afstand van deze loper.</param>
    public static IntervalProgress At(IntervalPlan plan, TimeSpan position, TimeSpan active, double meters)
    {
        var progress = new IntervalProgress(new IntervalState(plan, 0, active - position, meters)) { _joinedAt = active };
        progress.Advance(active, meters);
        return progress;
    }

    public IntervalState State { get; private set; } = state;

    public IntervalPlan Plan => State.Plan;

    /// <summary>Het huidige blok, of <c>null</c> als het schema klaar is.</summary>
    public IntervalStep? Current => At(State.Index);

    public IntervalStep? Next => At(State.Index + 1);

    /// <summary>Hoe elk blok ging, ook dat waar de loper nu in zit.</summary>
    /// <param name="active">Looptijd tot nu toe.</param>
    /// <param name="meters">Gelopen afstand tot nu toe.</param>
    public IReadOnlyList<BlockResult> Results(TimeSpan active, double meters) =>
        Current is null || active - Max(State.StartedAt, _joinedAt) < MinResultTime
            ? State.Results ?? []
            : Record(active, meters);

    /// <returns><c>true</c> als er een nieuw blok is begonnen of het schema net klaar is.</returns>
    public bool Advance(TimeSpan active, double meters)
    {
        var before = State.Index;

        // Een lus: na een haperende telefoon kunnen er meer blokken voorbij zijn.
        while (Current is { } step)
        {
            if (step.Block.Duration is { } duration)
            {
                if (active - State.StartedAt < duration)
                {
                    break;
                }

                // Vanaf het geplande einde, zodat een late controle het schema niet laat verschuiven.
                var end = State.StartedAt + duration;
                State = State with { Index = State.Index + 1, StartedAt = end, StartMeters = meters, Results = Record(end, meters) };
            }
            else
            {
                var length = step.Block.Meters ?? 0;
                if (meters - State.StartMeters < length)
                {
                    break;
                }

                var end = State.StartMeters + length;
                State = State with { Index = State.Index + 1, StartedAt = active, StartMeters = end, Results = Record(active, end) };
            }
        }

        return State.Index != before;
    }

    /// <summary>Begint nu aan het volgende blok, ook als het huidige nog niet om is.</summary>
    public void Skip(TimeSpan active, double meters)
    {
        if (Current is not null)
        {
            State = State with { Index = State.Index + 1, StartedAt = active, StartMeters = meters, Results = Record(active, meters) };
        }
    }

    /// <summary>Resterende tijd in dit blok, of <c>null</c> als het blok op afstand gaat of het schema klaar is.</summary>
    public TimeSpan? TimeLeft(TimeSpan active) =>
        Current?.Block.Duration is { } duration ? Max(duration - (active - State.StartedAt), TimeSpan.Zero) : null;

    /// <summary>Resterende meters in dit blok, of <c>null</c> als het blok op tijd gaat of het schema klaar is.</summary>
    public double? MetersLeft(double meters) =>
        Current?.Block.Meters is { } length ? Math.Clamp(length - (meters - State.StartMeters), 0, length) : null;

    /// <summary>Waar dit moment in het schema valt, geteld vanaf het begin en zonder overgeslagen stukken. Alleen bij blokken op tijd.</summary>
    public TimeSpan Position(TimeSpan active) =>
        _steps.Take(State.Index).Aggregate(active - State.StartedAt, (total, s) => total + (s.Block.Duration ?? TimeSpan.Zero));

    /// <summary>Gemiddeld tempo in dit blok; <c>null</c> zolang er te weinig is gelopen om iets te zeggen.</summary>
    public TimeSpan? Pace(TimeSpan active, double meters) =>
        meters - State.StartMeters >= MinPaceMeters
            ? Paces.PerKilometer(meters - State.StartMeters, active - Max(State.StartedAt, _joinedAt))
            : null;

    private IntervalStep? At(int index) => index < _steps.Count ? _steps[index] : null;

    private IReadOnlyList<BlockResult> Record(TimeSpan end, double meters)
    {
        var from = Max(State.StartedAt, _joinedAt);
        return end <= from
            ? State.Results ?? []
            : [.. State.Results ?? [], new BlockResult(Current!.Block.Kind, end - from, Math.Max(0, meters - State.StartMeters), Current.Block.Pace)];
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
