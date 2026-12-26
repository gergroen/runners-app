using RunnersApp.Core.Activities;

namespace RunnersApp.Core.Intervals;

/// <summary>Hoe hard iemand loopt, om blokken op tijd om te rekenen naar een afstand.</summary>
public sealed record PaceGuess(TimeSpan Easy, TimeSpan Fast)
{
    /// <summary>Voor wie nog geen loopjes heeft.</summary>
    public static readonly PaceGuess Default = At(TimeSpan.FromSeconds(390));

    private const int Runs = 10;
    private const double MinMeters = 1_000;

    /// <summary>Tempo ligt bij de meeste lopers rond de 15 procent onder een rustige loop.</summary>
    private const double FastPart = 0.85;

    /// <summary>Het middelste tempo van de laatste gewone loopjes; een wedstrijd of interval zegt niets over rustig lopen.</summary>
    public static PaceGuess From(IEnumerable<Activity> activities)
    {
        var paces = activities
            .Where(a => a.Type is not (ActivityType.Interval or ActivityType.Race) && a.DistanceMeters >= MinMeters && a.Pace is not null)
            .OrderByDescending(a => a.StartedAt)
            .Take(Runs)
            .Select(a => a.Pace!.Value)
            .Order()
            .ToList();
        return paces.Count == 0 ? Default : At(paces[paces.Count / 2]);
    }

    public TimeSpan For(IntervalBlock block) => block.Pace ?? (block.Kind == BlockKind.Fast ? Fast : Easy);

    private static PaceGuess At(TimeSpan easy) => new(WholeSeconds(easy), WholeSeconds(easy * FastPart));

    // Zoals een tempo op het scherm staat, zodat overnemen wat er staat niets verandert.
    private static TimeSpan WholeSeconds(TimeSpan pace) => TimeSpan.FromSeconds(Math.Floor(pace.TotalSeconds + 0.001));
}

/// <summary>Een stuk van de route waarop een blok valt, in meters vanaf het begin van de route.</summary>
public sealed record IntervalStretch(IntervalStep Step, double From, double To);

/// <summary>
/// Een intervalschema uitgelegd over een route: waar loop je welk blok? Blokken op afstand liggen vast,
/// blokken op tijd zijn een schatting.
/// </summary>
/// <param name="Stretches">De blokken op volgorde, voor zover ze op de route passen.</param>
/// <param name="EndMeters">Waar het schema klaar is; kan voorbij het eind van de route liggen.</param>
public sealed record IntervalLayout(IReadOnlyList<IntervalStretch> Stretches, double EndMeters)
{
    /// <summary>Het hele schema vanaf het begin van de route.</summary>
    public static IntervalLayout For(IntervalPlan plan, double routeMeters, PaceGuess paces) =>
        For(new IntervalProgress(plan), TimeSpan.Zero, 0, 0, routeMeters, paces);

    /// <summary>Wat er nog komt, vanaf waar de loper nu is.</summary>
    /// <param name="progress">Waar de loper in het schema is.</param>
    /// <param name="active">Looptijd tot nu toe, zonder pauzes.</param>
    /// <param name="meters">Gelopen afstand tot nu toe.</param>
    /// <param name="along">Waar de loper op de route is.</param>
    /// <param name="routeMeters">Lengte van de route.</param>
    /// <param name="paces">Tempo voor blokken op tijd zonder doeltempo.</param>
    public static IntervalLayout For(IntervalProgress progress, TimeSpan active, double meters, double along, double routeMeters, PaceGuess paces)
    {
        var stretches = new List<IntervalStretch>();
        var from = along;
        foreach (var (index, step) in progress.Plan.Steps().Index().Skip(progress.State.Index))
        {
            // Van het huidige blok telt alleen wat er nog over is.
            var isCurrent = index == progress.State.Index;
            var length = step.Block.Duration is { } duration
                ? 1000 * ((isCurrent ? progress.TimeLeft(active) : duration) / paces.For(step.Block))
                : isCurrent ? progress.MetersLeft(meters) : step.Block.Meters;
            var to = from + (length ?? 0);
            if (from < routeMeters && to > from)
            {
                stretches.Add(new IntervalStretch(step, from, Math.Min(to, routeMeters)));
            }

            from = to;
        }

        return new IntervalLayout(stretches, from);
    }
}
