namespace RunnersApp.Core.Tracks;

/// <summary>Een klein stukje van een loop, voor een grafiek.</summary>
/// <param name="FromMeters">Waar het stukje begint.</param>
/// <param name="ToMeters">Waar het eindigt.</param>
/// <param name="Pace">Tempo per kilometer; <c>null</c> als de loper er vooral stilstond of als er geen tijden zijn.</param>
/// <param name="Elevation">Hoogte in het midden, in meters.</param>
/// <param name="HeartRate">Gemiddelde hartslag.</param>
public sealed record RunSample(double FromMeters, double ToMeters, TimeSpan? Pace, double? Elevation, int? HeartRate)
{
    public double MiddleMeters => (FromMeters + ToMeters) / 2;
}
