using Microsoft.JSInterop;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

/// <summary>Omgevingen bewaren om zonder internet te kunnen tekenen. Leeft buiten de pagina, zodat het ophalen doorgaat als je verder kijkt.</summary>
public sealed class OfflineMaps(PdokClient pdok, MapCache cache, RunnersData data)
{
    // Rustig aan: PDOK is er voor iedereen, en de app moet ondertussen blijven reageren.
    private const int PathsAtOnce = 4;
    private const int ImagesAtOnce = 8;

    private bool _stop;
    private Task _job = Task.CompletedTask;

    public event Action? Changed;

    public IReadOnlyList<OfflineArea> Areas { get; private set; } = [];

    /// <summary>De omgeving die nu wordt opgehaald.</summary>
    public OfflineArea? Current { get; private set; }

    /// <summary>Hoe ver dat is, van 0 tot 1.</summary>
    public double Progress { get; private set; }

    public string? Problem { get; private set; }

    public async Task LoadAsync()
    {
        if (Current is null)
        {
            Areas = await data.GetOfflineAreasAsync();
            Changed?.Invoke();
        }
    }

    public Task AddAsync(TrackPoint center) => SaveAsync(new OfflineArea
    {
        Id = Guid.CreateVersion7(),
        Name = "Omgeving",
        Latitude = center.Latitude,
        Longitude = center.Longitude,
        SavedOn = data.Today,
    });

    /// <summary>Haalt een omgeving op: helemaal opnieuw, of alleen wat er nog ontbreekt als het vorige keer stopte.</summary>
    public Task SaveAsync(OfflineArea area) => Current is null ? _job = RunAsync(area) : _job;

    public void Stop() => _stop = true;

    public Task DeleteAsync(OfflineArea area) => TryAsync(async () =>
    {
        // Omgevingen kunnen elkaar overlappen.
        var others = Areas.Where(a => a.Id != area.Id).ToList();
        await StoreAsync(others);
        await cache.RemoveAsync([.. Urls(area).Concat(OldUrls(area)).Except(others.SelectMany(a => Urls(a).Concat(OldUrls(a))))]);
    });

    public async Task ClearAsync()
    {
        // Eerst laten uitlopen, anders bewaart hij na het wissen alsnog iets.
        _stop = true;
        await _job;
        await TryAsync(cache.ClearAsync);
        Areas = [];
        Changed?.Invoke();
    }

    private async Task RunAsync(OfflineArea area)
    {
        var refresh = area.IsComplete;
        (Current, Progress, Problem, _stop) = (area, 0, null, false);
        Changed?.Invoke();
        try
        {
            if (Areas.All(a => a.Id != area.Id) && await pdok.GetTownAsync(new TrackPoint(area.Latitude, area.Longitude)) is { } town)
            {
                Current = area = area with { Name = $"Omgeving {town}" };
            }

            // Eerst noteren: stopt de app halverwege, dan is te zien dat er iets staat.
            await StoreAsync(Current = area with { IsComplete = false, SavedOn = data.Today });
            await FetchAsync(area, refresh);
            Current = Current with { IsComplete = !_stop };
            if (!_stop)
            {
                await cache.RemoveAsync([.. OldUrls(area)]);
            }
        }
        catch (Exception e) when (e is MapServiceException or StorageException)
        {
            Problem = e.Message;
        }
        catch (JSException)
        {
            Problem = "Bewaren is gestopt. Kijk of je internet hebt en of er genoeg opslag vrij is.";
        }

        var saved = Current;
        Current = null;
        if (Areas.Any(a => a.Id == saved.Id))
        {
            await TryAsync(async () => await StoreAsync(saved with { Bytes = await cache.MeasureAsync(Urls(saved)) }));
        }

        Changed?.Invoke();
    }

    private static string[] Urls(OfflineArea area) => [.. area.PathTiles().Select(Pdok.PathsUrl), .. ImageUrls(area)];

    private static IEnumerable<string> ImageUrls(OfflineArea area) => area.MapTiles().Where(Pdok.Covers).Select(t => Pdok.MapUrl(t, aerial: false));

    /// <summary>De gekleurde kaart van een oudere app. Zolang de omgeving niet is bijgewerkt, toont de service worker die nog.</summary>
    private static IEnumerable<string> OldUrls(OfflineArea area) => area.MapTiles().Where(Pdok.Covers).Select(Pdok.ColorMapUrl);

    private async Task FetchAsync(OfflineArea area, bool refresh)
    {
        var (paths, images) = (area.PathTiles(), ImageUrls(area).ToArray());
        if (!refresh)
        {
            var missing = (await cache.GetMissingAsync(Urls(area))).ToHashSet();
            (paths, images) = ([.. paths.Where(t => missing.Contains(Pdok.PathsUrl(t)))], [.. images.Where(missing.Contains)]);
        }

        var (done, total) = (0, paths.Count + images.Length);
        foreach (var chunk in paths.Chunk(PathsAtOnce))
        {
            await Task.WhenAll(chunk.Select(async tile => await cache.SavePathsAsync(tile, await pdok.FetchPathsAsync(tile))));
            if (Advance(chunk.Length))
            {
                return;
            }
        }

        foreach (var chunk in images.Chunk(ImagesAtOnce))
        {
            await cache.SaveImagesAsync(chunk);
            if (Advance(chunk.Length))
            {
                return;
            }
        }

        bool Advance(int count)
        {
            done += count;
            Progress = (double)done / total;
            Changed?.Invoke();
            return _stop;
        }
    }

    private Task StoreAsync(OfflineArea area) =>
        StoreAsync([.. Areas.Select(a => a.Id == area.Id ? area : a), .. Areas.Any(a => a.Id == area.Id) ? Array.Empty<OfflineArea>() : [area]]);

    private async Task StoreAsync(IReadOnlyList<OfflineArea> areas)
    {
        await data.SaveOfflineAreasAsync(areas);
        Areas = areas;
        Changed?.Invoke();
    }

    private async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (e is JSException or StorageException)
        {
            Problem ??= "De opslag van dit apparaat werkt niet mee. Probeer het nog eens.";
        }

        Changed?.Invoke();
    }
}
