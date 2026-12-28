using RunnersApp.Core.Activities;

namespace RunnersApp.Core.Intervals;

/// <summary>Hoe een blok van een intervalschema echt ging.</summary>
/// <param name="Kind">Soort blok.</param>
/// <param name="Duration">Hoe lang het duurde.</param>
/// <param name="Meters">Hoe ver de loper kwam.</param>
/// <param name="Target">Doeltempo per kilometer, als het blok dat had.</param>
public sealed record BlockResult(BlockKind Kind, TimeSpan Duration, double Meters, TimeSpan? Target = null)
{
    /// <summary>Korter dan dit is de GPS te grof voor een tempo.</summary>
    private const double MinPaceMeters = 30;

    public TimeSpan? Pace => Meters < MinPaceMeters ? null : Paces.PerKilometer(Meters, Duration);

    public bool IsValid => Duration > TimeSpan.Zero && Duration < TimeSpan.FromDays(1) && Meters is >= 0 and < 1_000_000;
}
