namespace RunnersApp.Core.Routes;

public sealed record SavedRoute
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required double DistanceMeters { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public double ElevationGainMeters { get; init; }

    public bool HasTrack { get; init; }

    /// <summary>De route op de site waar hij vandaan komt, als die bekend is.</summary>
    public RouteLink? Link { get; init; }
}
