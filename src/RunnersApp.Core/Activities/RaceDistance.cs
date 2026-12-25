namespace RunnersApp.Core.Activities;

public sealed record BestEffort(string DistanceKey, TimeSpan Duration);

/// <summary>De afstanden waarop persoonlijke records worden bijgehouden.</summary>
public sealed record RaceDistance(string Key, string Name, double Meters)
{
    public static IReadOnlyList<RaceDistance> All { get; } =
    [
        new("1k", "1 km", 1_000),
        new("5k", "5 km", 5_000),
        new("10k", "10 km", 10_000),
        new("15k", "15 km", 15_000),
        new("10em", "10 Engelse mijl", 16_093.44),
        new("hm", "Halve marathon", 21_097.5),
        new("m", "Marathon", 42_195),
    ];

    public static RaceDistance? Find(string key) => All.FirstOrDefault(d => d.Key == key);
}
