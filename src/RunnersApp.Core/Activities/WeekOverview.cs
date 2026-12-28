namespace RunnersApp.Core.Activities;

/// <summary>Deze week naast de vorige, en hoe ver het weekdoel is.</summary>
/// <param name="Current">Deze week tot nu toe.</param>
/// <param name="Previous">De hele vorige week.</param>
/// <param name="PreviousSoFar">De vorige week tot en met dezelfde dag, om eerlijk te vergelijken.</param>
/// <param name="GoalMeters">Het doel per week, als de loper dat heeft.</param>
public sealed record WeekOverview(PeriodTotal Current, PeriodTotal Previous, PeriodTotal PreviousSoFar, double? GoalMeters)
{
    public const double MinGoalMeters = 1_000;
    public const double MaxGoalMeters = 300_000;

    /// <summary>Hoe ver het weekdoel is, van 0 tot 1.</summary>
    public double? Progress => GoalMeters is > 0 and var goal ? Math.Min(1, Current.DistanceMeters / goal) : null;

    public double? LeftMeters => GoalMeters is { } goal ? Math.Max(0, goal - Current.DistanceMeters) : null;

    public static WeekOverview For(IReadOnlyList<Activity> activities, DateOnly today, double? goalMeters)
    {
        var lastWeek = today.AddDays(-7);
        return new WeekOverview(
            Statistics.ForPeriod(activities, PeriodKind.Week, today),
            Statistics.ForPeriod(activities, PeriodKind.Week, lastWeek),
            Statistics.ForPeriod(activities.Where(a => a.Date <= lastWeek), PeriodKind.Week, lastWeek),
            goalMeters);
    }
}
