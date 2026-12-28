namespace RunnersApp.Core.Activities;

/// <summary>Een paar schoenen, om bij te houden hoeveel erop gelopen is.</summary>
public sealed record Shoe
{
    /// <summary>De meeste merken en winkels noemen 500 tot 800 kilometer.</summary>
    public const double DefaultLimitMeters = 700_000;

    /// <summary>Vanaf hier is het handig om een nieuw paar te gaan zoeken.</summary>
    private const double AlmostWorn = 0.9;

    public required Guid Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Wat er al op gelopen was voordat ze in de app kwamen.</summary>
    public double StartMeters { get; init; }

    /// <summary>Na zoveel meter zijn ze aan vervanging toe.</summary>
    public double LimitMeters { get; init; } = DefaultLimitMeters;

    /// <summary>Niet meer in gebruik: blijft bij oude loopjes staan, maar is niet meer te kiezen.</summary>
    public bool IsRetired { get; init; }

    public bool IsValid => Name is not null && StartMeters is >= 0 and < 100_000_000 && LimitMeters is > 0 and < 100_000_000;

    public ShoeUse Use(IEnumerable<Activity> activities)
    {
        var runs = activities.Where(a => a.ShoeId == Id).ToList();
        return new ShoeUse(this, StartMeters + runs.Sum(a => a.DistanceMeters), runs.Count);
    }

    /// <summary>De schoenen die de loper het laatst aanhad, zijn meestal ook die van de volgende loop.</summary>
    public static Guid? Latest(IEnumerable<Activity> activities, IReadOnlyList<Shoe> shoes) =>
        activities.OrderByDescending(a => a.StartedAt).Select(a => a.ShoeId).FirstOrDefault(id => shoes.Any(s => s.Id == id && !s.IsRetired))
            ?? (shoes.Where(s => !s.IsRetired).ToList() is [var only] ? only.Id : null);

    public sealed record ShoeUse(Shoe Shoe, double Meters, int Runs)
    {
        public double Part => Math.Min(1, Meters / Shoe.LimitMeters);

        public bool IsWorn => Meters >= Shoe.LimitMeters;

        public bool IsAlmostWorn => !IsWorn && Meters >= Shoe.LimitMeters * AlmostWorn;
    }
}
