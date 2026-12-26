using RunnersApp.Core.Routes;
using RunnersApp.Core.Sharing;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

/// <summary>
/// Haalt paden, plaatsen en hoogtes op bij PDOK. Het enige in de app dat gegevens van buiten haalt, en
/// alleen als de loper de kaart heeft aangezet. PDOK krijgt een gebied of zoekwoord, nooit een loop.
/// </summary>
public sealed class PdokClient(HttpClient http, MapCache cache)
{
    /// <summary>De paden in een vak: wat er op het apparaat staat, en anders van PDOK.</summary>
    /// <exception cref="MapServiceException">De paden zijn niet bewaard en niet op te halen.</exception>
    public async Task<IReadOnlyList<PathSegment>> GetPathsAsync(PathTile tile) =>
        await cache.GetPathsAsync(tile) ?? await FetchPathsAsync(tile);

    /// <exception cref="MapServiceException">De paden zijn niet op te halen.</exception>
    public async Task<IReadOnlyList<PathSegment>> FetchPathsAsync(PathTile tile)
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

    /// <returns>De naam van de woonplaats, of <c>null</c> als daar niets is, zoals op zee.</returns>
    /// <exception cref="MapServiceException">De naam is niet op te halen.</exception>
    public async Task<string?> GetTownAsync(TrackPoint point) =>
        Pdok.ReadPlaces(await GetAsync(Pdok.TownUrl(point))) is [var town, ..] ? town.Name.Split(',')[0] : null;

    /// <returns>De straat bij een plek, bijvoorbeeld Sloterweg, Amsterdam.</returns>
    /// <exception cref="MapServiceException">De naam is niet op te halen.</exception>
    public async Task<string?> GetStreetAsync(TrackPoint point) =>
        Pdok.ReadPlaces(await GetAsync(Pdok.StreetUrl(point))) is [var street, ..] ? street.Name : null;

    /// <summary>De kaart zelf, om in een afbeelding te zetten. Mist er een stuk, dan liever geen kaart.</summary>
    public async Task<IReadOnlyList<MapPicture>> GetPicturesAsync(MapView view)
    {
        try
        {
            return await Task.WhenAll(view.Tiles().Select(async tile =>
                new MapPicture(tile, $"data:image/png;base64,{Convert.ToBase64String(await GetAsync(Pdok.MapUrl(tile, aerial: false)))}")));
        }
        catch (MapServiceException)
        {
            return [];
        }
    }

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
