using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

internal static class TestTracks
{
    public static readonly DateTimeOffset Start = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Lengte van een breedtegraad op de bol waarmee <see cref="Geo"/> rekent.</summary>
    public const double MetersPerDegree = 111_195.08;

    /// <summary>Recht naar het noorden vanaf Den Hoorn, een punt per <paramref name="step"/> meter.</summary>
    public static List<TrackPoint> Straight(double meters, double secondsPerKm, double step = 10, DateTimeOffset? start = null, double fromMeters = 0) =>
        [.. Enumerable.Range(0, (int)Math.Round(meters / step) + 1).Select(i => new TrackPoint(
            52 + ((fromMeters + (i * step)) / MetersPerDegree),
            4.3,
            0,
            (start ?? Start).AddSeconds(i * step * secondsPerKm / 1000)))];
}
