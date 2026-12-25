using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

public sealed record SavedRoute
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required double DistanceMeters { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public double ElevationGainMeters { get; init; }

    public bool HasTrack { get; init; }

    /// <summary>De punten waarmee de route getekend is, om hem later te kunnen aanpassen.</summary>
    public IReadOnlyList<SavedStop>? Drawing { get; init; }
}

/// <param name="Latitude">Breedtegraad.</param>
/// <param name="Longitude">Lengtegraad.</param>
/// <param name="Leg">Hoe de lijn hiernaartoe gemaakt is.</param>
/// <param name="Line">De lijn hiernaartoe (<see cref="TrackCodec"/>); ontbreekt bij het startpunt.</param>
public sealed record SavedStop(double Latitude, double Longitude, LegKind Leg, string? Line = null)
{
    /// <exception cref="FormatException">De bewaarde lijn is beschadigd.</exception>
    public RouteStop ToStop() => Geo.IsValid(Latitude, Longitude)
        ? new RouteStop(new TrackPoint(Latitude, Longitude), Leg) { Line = Line is null ? [] : TrackCodec.Decode(Line).Points }
        : throw new FormatException("Ongeldige coördinaten.");
}
