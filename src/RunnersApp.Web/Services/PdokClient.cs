using RunnersApp.Core.Routes;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

/// <summary>
/// Haalt paden, plaatsen en hoogtes op bij PDOK. Het enige in de app dat gegevens van buiten haalt, en
/// alleen als de loper de kaart heeft aangezet. PDOK krijgt een gebied of zoekwoord, nooit een loop.
/// </summary>
public sealed class PdokClient(HttpClient http)
{
    public async Task<IReadOnlyList<PathSegment>> GetPathsAsync(PathTile tile)
    {
        var all = new List<PathSegment>();
        for (var url = Pdok.PathsUrl(tile); url is not null;)
        {
            (var segments, url) = Pdok.ReadPaths(await GetAsync(url));
            all.AddRange(segments);
        }

        return all;
    }

    public async Task<IReadOnlyList<Place>> SearchAsync(string text) => Pdok.ReadPlaces(await GetAsync(Pdok.PlacesUrl(text)));

    /// <returns>De route met hoogtes, of <c>null</c> als er voor dit gebied geen zijn.</returns>
    public async Task<Track?> AddHeightsAsync(Track track) => ElevationGrid.Read(await GetAsync(Pdok.HeightsUrl(track))).AddTo(track);

    private async Task<byte[]> GetAsync(string url)
    {
        try
        {
            return await http.GetByteArrayAsync(url);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new MapServiceException("De kaartgegevens zijn nu niet op te halen. Kijk of je internet hebt en probeer het nog eens.", e);
        }
    }
}
