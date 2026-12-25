namespace RunnersApp.Core.Activities;

public enum PeriodKind
{
    Week,
    Month,
    Year,
}

public sealed record PeriodTotal(
    DateOnly Start,
    PeriodKind Kind,
    int Count,
    double DistanceMeters,
    TimeSpan Duration,
    double ElevationGainMeters)
{
    public TimeSpan? Pace => Paces.PerKilometer(DistanceMeters, Duration);
}

public sealed record PersonalRecord(RaceDistance Distance, TimeSpan Duration, Activity Activity)
{
    public TimeSpan Pace => Duration / (Distance.Meters / 1000);
}

public static class Statistics
{
    /// <summary>De laatste <paramref name="periods"/> periodes tot en met die van vandaag, oudste eerst.</summary>
    public static IReadOnlyList<PeriodTotal> ByPeriod(
        IEnumerable<Activity> activities,
        PeriodKind kind,
        int periods,
        DateOnly today)
    {
        var groups = activities.ToLookup(a => StartOf(a.Date, kind));
        var current = StartOf(today, kind);

        return [.. Enumerable.Range(0, periods)
            .Select(i => Move(current, kind, i - periods + 1))
            .Select(start => Total(groups[start], start, kind))];
    }

    public static PeriodTotal ForPeriod(IEnumerable<Activity> activities, PeriodKind kind, DateOnly day)
    {
        var start = StartOf(day, kind);
        return Total(activities.Where(a => StartOf(a.Date, kind) == start), start, kind);
    }

    /// <summary>
    /// Aantal weken op rij met minstens een loop. De huidige week telt mee zodra er is gelopen,
    /// maar breekt de reeks nog niet als dat niet zo is.
    /// </summary>
    public static int WeekStreak(IEnumerable<Activity> activities, DateOnly today)
    {
        var weeks = activities.Select(a => StartOf(a.Date, PeriodKind.Week)).ToHashSet();
        var week = StartOf(today, PeriodKind.Week);
        if (!weeks.Contains(week))
        {
            week = week.AddDays(-7);
        }

        var streak = 0;
        while (weeks.Contains(week))
        {
            streak++;
            week = week.AddDays(-7);
        }

        return streak;
    }

    /// <summary>Per afstand de snelste tijd; bij gelijke tijden telt de oudste.</summary>
    public static IReadOnlyList<PersonalRecord> Records(IEnumerable<Activity> activities)
    {
        var efforts = activities
            .SelectMany(a => a.BestEfforts.Select(e => (Activity: a, Effort: e)))
            .ToLookup(x => x.Effort.DistanceKey);

        return [.. RaceDistance.All
            .Where(d => efforts.Contains(d.Key))
            .Select(d =>
            {
                var best = efforts[d.Key]
                    .OrderBy(x => x.Effort.Duration)
                    .ThenBy(x => x.Activity.StartedAt)
                    .First();
                return new PersonalRecord(d, best.Effort.Duration, best.Activity);
            })];
    }

    public static DateOnly StartOf(DateOnly day, PeriodKind kind) => kind switch
    {
        PeriodKind.Week => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
        PeriodKind.Month => new DateOnly(day.Year, day.Month, 1),
        _ => new DateOnly(day.Year, 1, 1),
    };

    private static DateOnly Move(DateOnly start, PeriodKind kind, int steps) => kind switch
    {
        PeriodKind.Week => start.AddDays(7 * steps),
        PeriodKind.Month => start.AddMonths(steps),
        _ => start.AddYears(steps),
    };

    private static PeriodTotal Total(IEnumerable<Activity> activities, DateOnly start, PeriodKind kind)
    {
        var list = activities.ToList();
        return new PeriodTotal(
            start,
            kind,
            list.Count,
            list.Sum(a => a.DistanceMeters),
            TimeSpan.FromTicks(list.Sum(a => a.Duration.Ticks)),
            list.Sum(a => a.ElevationGainMeters));
    }
}
