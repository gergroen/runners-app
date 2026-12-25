using RunnersApp.Core.Routes;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web;

internal static class SavedRouteFactory
{
    public static SavedRoute Create(string name, Track track, RouteLink? link) => new()
    {
        Id = Guid.CreateVersion7(),
        Name = name,
        DistanceMeters = track.DistanceMeters,
        ElevationGainMeters = track.ElevationGainMeters,
        CreatedAt = DateTimeOffset.Now,
        HasTrack = true,
        Link = link,
    };
}
