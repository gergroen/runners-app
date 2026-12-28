using RunnersApp.Core.Formatting;
using RunnersApp.Core.Intervals;

namespace RunnersApp.Core.Planning;

/// <summary>Een loop uit een trainingsplan, nog zonder dag.</summary>
/// <param name="Name">Korte naam.</param>
/// <param name="Advice">Hoe de loper hem loopt.</param>
/// <param name="Plan">Het schema met fluitje, als de loop dat heeft.</param>
/// <param name="Meters">De afstand, bij een loop zonder schema.</param>
public sealed record TrainingRun(string Name, string Advice, IntervalPlan? Plan = null, double? Meters = null);

/// <summary>Een plan van een aantal weken naar een afstand toe. Het rustig opbouwen is een vuistregel, geen medisch advies.</summary>
/// <param name="Key">Kenmerk; staat ook bij de geplande lopen.</param>
/// <param name="Name">Naam voor de loper.</param>
/// <param name="For">Voor wie het bedoeld is.</param>
/// <param name="Weeks">Per week de lopen, op volgorde.</param>
public sealed record TrainingPlan(string Key, string Name, string For, IReadOnlyList<IReadOnlyList<TrainingRun>> Weeks)
{
    public static IReadOnlyList<TrainingPlan> All { get; } = [ToFive(), ToTen()];

    public int RunsPerWeek => Weeks[0].Count;

    public static TrainingPlan? Find(string? key) => All.FirstOrDefault(p => p.Key == key);

    /// <summary>Dagen die voor de meeste mensen uitkomen, met steeds een rustdag ertussen.</summary>
    public static IReadOnlyList<DayOfWeek> UsualDays { get; } = [DayOfWeek.Tuesday, DayOfWeek.Thursday, DayOfWeek.Sunday];

    /// <summary>Zegt wat er schort aan de gekozen dagen, of <c>null</c> als het klopt.</summary>
    public string? CheckDays(IReadOnlyCollection<DayOfWeek> days) =>
        days.Count != RunsPerWeek ? $"Kies {Dutch.Number(RunsPerWeek)} dagen; je hebt er nu {Dutch.Number(days.Count)}." : null;

    /// <summary>Zet alle lopen op een dag. Elke week begint op maandag; dagen die al geweest zijn schuiven naar de week erna.</summary>
    /// <param name="days">De dagen van de week waarop de loper loopt.</param>
    /// <param name="time">Hoe laat.</param>
    /// <param name="now">De klok van de loper; de eerste loop is daarna.</param>
    /// <param name="zone">De tijdzone van de loper.</param>
    public IReadOnlyList<PlannedRun> Schedule(IReadOnlyCollection<DayOfWeek> days, TimeOnly time, DateTimeOffset now, TimeZoneInfo zone)
    {
        // Maandag is hier dag 0.
        int[] offsets = [.. days.Select(d => ((int)d + 6) % 7).Order()];
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        if (At(monday.AddDays(offsets[0])) <= now)
        {
            monday = monday.AddDays(7);
        }

        var id = Guid.CreateVersion7();
        return
        [
            .. Weeks.Index().SelectMany(week => week.Item.Zip(offsets, (run, offset) => new PlannedRun
            {
                Id = Guid.CreateVersion7(),
                Name = run.Name,
                Advice = run.Advice,
                StartsAt = At(monday.AddDays((week.Index * 7) + offset)),
                Plan = run.Plan,
                Meters = run.Meters,
                Training = new TrainingStep(id, Key, week.Index + 1),
            })),
        ];

        DateTimeOffset At(DateOnly day)
        {
            var local = day.ToDateTime(time);
            return new DateTimeOffset(local, zone.GetUtcOffset(local));
        }
    }

    private static TrainingPlan ToFive()
    {
        const string advice = "Tempo is rustig hardlopen, zo dat je nog kunt praten. Herstel is wandelen.";
        IReadOnlyList<TrainingRun> Week(params (int Repeats, double Run, double Walk)[] runs) =>
        [
            .. runs.Select(r => new TrainingRun(
                r.Repeats == 1 ? $"{Dutch.Number(r.Run)} minuten achter elkaar" : $"{Dutch.Number(r.Repeats)} × {Dutch.Number(r.Run, r.Run % 1 == 0 ? 0 : 1)} min hardlopen",
                advice,
                r.Repeats == 1
                    ? Simple($"{Dutch.Number(r.Run)} minuten", r.Run)
                    : PlanTemplate.Timed($"{Dutch.Number(r.Repeats)} × {Dutch.Number(r.Run, r.Run % 1 == 0 ? 0 : 1)} min", 5, r.Repeats, PlanTemplate.Fast(r.Run), PlanTemplate.Easy(r.Walk), 5))),
        ];

        return new TrainingPlan(
            "5km",
            "Naar 5 kilometer",
            "Voor wie nog niet hardloopt en een halfuur kan wandelen.",
            [
                Week((8, 1, 1.5), (8, 1, 1.5), (9, 1, 1.5)),
                Week((7, 1.5, 1.5), (7, 1.5, 1.5), (8, 1.5, 1.5)),
                Week((6, 2, 1.5), (6, 2, 1.5), (7, 2, 1.5)),
                Week((5, 3, 1.5), (5, 3, 1.5), (6, 3, 1.5)),
                Week((4, 4, 2), (4, 5, 2), (4, 5, 2)),
                Week((3, 7, 2), (3, 7, 2), (3, 8, 2)),
                Week((2, 10, 2), (2, 12, 2), (2, 12, 1.5)),
                Week((2, 15, 2), (2, 15, 1.5), (1, 22, 0)),
                Week((1, 25, 0), (1, 25, 0), (1, 30, 0)),
            ]);

        static IntervalPlan Simple(string name, double minutes) => new()
        {
            Id = Guid.Empty,
            Name = name,
            WarmUp = TimeSpan.FromMinutes(5),
            Repeats = 1,
            Blocks = [PlanTemplate.Fast(minutes)],
            CoolDown = TimeSpan.FromMinutes(5),
        };
    }

    private static TrainingPlan ToTen()
    {
        static IReadOnlyList<TrainingRun> Week(int repeats, double fast, double easy, double steady, double far) =>
        [
            new(
                $"{Dutch.Number(repeats)} × {Dutch.Number(fast)} min tempo",
                "Tempo is stevig, maar zo dat je alle herhalingen even hard kunt lopen. Herstel is dribbelen of wandelen.",
                PlanTemplate.Timed($"{Dutch.Number(repeats)} × {Dutch.Number(fast)} min", 10, repeats, PlanTemplate.Fast(fast), PlanTemplate.Easy(easy), 5)),
            new($"Rustig {Kilometers(steady)}", "Zo rustig dat je makkelijk kunt praten.", Meters: steady * 1000),
            new($"Lange duurloop {Kilometers(far)}", "Rustig aan. Het gaat om de afstand, niet om de tijd.", Meters: far * 1000),
        ];

        static string Kilometers(double value) => $"{Dutch.Number(value, value % 1 == 0 ? 0 : 1)} km";

        return new TrainingPlan(
            "10km",
            "Van 5 naar 10 kilometer",
            "Voor wie 5 kilometer achter elkaar kan hardlopen.",
            [
                Week(6, 1, 1.5, 4, 5),
                Week(8, 1, 1.5, 4, 6),
                Week(5, 2, 1.5, 4.5, 6.5),
                Week(4, 2, 1.5, 4, 5.5),
                Week(6, 2, 1.5, 5, 7),
                Week(5, 3, 2, 5, 8),
                Week(4, 4, 2, 5, 9),
                Week(4, 1, 1.5, 4, 10),
            ]);
    }
}
