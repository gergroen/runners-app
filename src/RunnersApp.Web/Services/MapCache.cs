using Microsoft.JSInterop;
using RunnersApp.Core.Routes;

namespace RunnersApp.Web.Services;

/// <summary>De paden en kaartbeelden die op het apparaat staan, elk onder het adres waar ze vandaan komen.</summary>
public sealed class MapCache(IJSRuntime js)
{
    private readonly Lazy<Task<IJSObjectReference>> _module =
        new(() => js.InvokeAsync<IJSObjectReference>("import", "./js/offline.js").AsTask());

    /// <returns>De paden, of <c>null</c> als dit vak niet bewaard is.</returns>
    public async Task<IReadOnlyList<PathSegment>?> GetPathsAsync(PathTile tile)
    {
        try
        {
            return await (await _module.Value).InvokeAsync<string?>("readText", Pdok.PathsUrl(tile)) is { } text ? PathCodec.Decode(text) : null;
        }
        catch (Exception e) when (e is JSException or FormatException)
        {
            // Onleesbaar of geen opslag, bijvoorbeeld in een privévenster: dan gewoon ophalen.
            return null;
        }
    }

    public async Task SavePathsAsync(PathTile tile, IReadOnlyList<PathSegment> segments) =>
        await (await _module.Value).InvokeVoidAsync("saveText", Pdok.PathsUrl(tile), PathCodec.Encode(segments));

    /// <summary>Haalt kaartbeelden op en bewaart ze, buiten .NET om.</summary>
    public async Task SaveImagesAsync(string[] urls) => await (await _module.Value).InvokeVoidAsync("saveImages", (object)urls);

    /// <returns>De adressen die nog niet bewaard zijn.</returns>
    public async Task<string[]> GetMissingAsync(string[] urls) => await (await _module.Value).InvokeAsync<string[]>("missing", (object)urls);

    public async Task<long> MeasureAsync(string[] urls) => await (await _module.Value).InvokeAsync<long>("measure", (object)urls);

    public async Task RemoveAsync(string[] urls) => await (await _module.Value).InvokeVoidAsync("remove", (object)urls);

    public async Task ClearAsync() => await (await _module.Value).InvokeVoidAsync("clear");
}
