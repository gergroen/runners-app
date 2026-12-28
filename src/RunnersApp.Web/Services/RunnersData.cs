using Microsoft.JSInterop;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Planning;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

public sealed class RunnersData(LocalStore store, TimeProvider time) : IDisposable
{
    private const string Activities = "activities";
    private const string Routes = "routes";
    private const string Tracks = "tracks";
    private const string Settings = "settings";
    private const string SettingsKey = "app";
    private const string DraftKey = "recording";

    // Bij de instellingen en niet in een eigen tabel: een nieuwere databaseversie zou een opname in een
    // tabblad met de vorige app-versie afbreken.
    private const string PlansKey = "plans";
    private const string PlannedKey = "planned";
    private const string OfflineKey = "offline";
    private const string ShoesKey = "shoes";

    private static readonly RunnersJsonContext Json = RunnersJsonContext.Default;

    private DotNetObjectReference<RunnersData>? _self;

    /// <summary>Elk scherm vraagt ernaar, en jaren aan loopjes steeds opnieuw lezen duurt op een telefoon seconden.</summary>
    private Task<IReadOnlyList<Activity>>? _activities;

    public DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    /// <summary>Alle loopjes, de nieuwste voorop.</summary>
    public async Task<IReadOnlyList<Activity>> GetActivitiesAsync()
    {
        var loading = _activities ??= LoadActivitiesAsync();
        try
        {
            return await loading;
        }
        catch (StorageException) when (_activities == loading)
        {
            // De volgende keer opnieuw proberen.
            _activities = null;
            throw;
        }
    }

    public async Task<Activity?> GetActivityAsync(Guid id) => (await GetActivitiesAsync()).FirstOrDefault(a => a.Id == id);

    public async Task SaveActivityAsync(Activity activity, Track? track = null)
    {
        await store.WriteAsync(WithTrack(PutActivity(activity), activity.Id, track));
        await RememberAsync(activity.Id, activity);
    }

    /// <summary>Bewaart een loop die er nog niet was. Stond hij gepland, dan is die geplande loop nu gelopen.</summary>
    public async Task AddActivityAsync(Activity activity, Track? track = null)
    {
        await store.WriteAsync([.. WithTrack(PutActivity(activity), activity.Id, track), .. await TickOffAsync(activity, plannedRunId: null)]);
        await RememberAsync(activity.Id, activity);
    }

    /// <summary>Bewaart de opname en ruimt in dezelfde stap het concept op, zodat er nooit iets tussenuit valt.</summary>
    /// <param name="activity">De loop.</param>
    /// <param name="track">Het spoor.</param>
    /// <param name="plannedRunId">De geplande loop die de loper koos; zonder keuze telt welke er in de tijd bij past.</param>
    public async Task SaveRecordingAsync(Activity activity, Track track, Guid? plannedRunId)
    {
        await store.WriteAsync(
        [
            .. WithTrack(PutActivity(activity), activity.Id, track),
            .. await TickOffAsync(activity, plannedRunId),
            StoreChange.Delete(Settings, DraftKey),
        ]);
        await RememberAsync(activity.Id, activity);
    }

    public async Task DeleteActivityAsync(Guid id)
    {
        var planned = await GetPlannedRunsAsync();
        await store.WriteAsync(
        [
            StoreChange.Delete(Activities, id.ToString()),
            StoreChange.Delete(Tracks, id.ToString()),
            .. planned.Any(r => r.ActivityId == id) ? [PutPlanned([.. planned.Select(r => r.ActivityId == id ? r with { ActivityId = null } : r)])] : Array.Empty<StoreChange>(),
        ]);
        await RememberAsync(id, null);
    }

    public async Task<IReadOnlyList<SavedRoute>> GetRoutesAsync() =>
        [.. (await store.GetAllAsync(Routes, Json.SavedRouteArray)).OrderByDescending(r => r.CreatedAt)];

    public Task<SavedRoute?> GetRouteAsync(Guid id) => store.GetAsync(Routes, id.ToString(), Json.SavedRoute);

    public Task SaveRouteAsync(SavedRoute route, Track? track = null) =>
        store.WriteAsync(WithTrack(StoreChange.Put(Routes, route.Id.ToString(), route, Json.SavedRoute), route.Id, track));

    public Task DeleteRouteAsync(Guid id) =>
        store.WriteAsync(StoreChange.Delete(Routes, id.ToString()), StoreChange.Delete(Tracks, id.ToString()));

    public async Task<Track?> GetTrackAsync(Guid id) =>
        await store.GetTextAsync(Tracks, id.ToString()) is { } text ? TrackCodec.Decode(text) : null;

    public async Task<AppSettings> GetSettingsAsync() =>
        await store.GetAsync(Settings, SettingsKey, Json.AppSettings) ?? new AppSettings();

    /// <summary>Verandert een instelling en laat de rest staan, ook als die ergens anders net is aangepast.</summary>
    public async Task<AppSettings> UpdateSettingsAsync(Func<AppSettings, AppSettings> change)
    {
        var settings = change(await GetSettingsAsync());
        await store.WriteAsync(StoreChange.Put(Settings, SettingsKey, settings, Json.AppSettings));
        return settings;
    }

    /// <summary>De tempo's voor blokken zonder doeltempo: zelf ingesteld, of anders de standaard naar de laatste loopjes.</summary>
    public async Task<PaceGuess> GetPacesAsync() =>
        (await GetSettingsAsync()).Paces ?? PaceGuess.From(await GetActivitiesAsync());

    public async Task<IReadOnlyList<IntervalPlan>> GetPlansAsync() =>
        [.. (await store.GetAsync(Settings, PlansKey, Json.IntervalPlanArray) ?? []).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];

    public async Task SavePlanAsync(IntervalPlan plan) => await store.WriteAsync(PutPlans(Merge(await GetPlansAsync(), [plan], p => p.Id)));

    public async Task DeletePlanAsync(Guid id) =>
        await store.WriteAsync(PutPlans([.. (await GetPlansAsync()).Where(p => p.Id != id)]));

    /// <summary>Geplande lopen, de eerste voorop.</summary>
    public async Task<IReadOnlyList<PlannedRun>> GetPlannedRunsAsync() =>
        [.. (await store.GetAsync(Settings, PlannedKey, Json.PlannedRunArray) ?? []).OrderBy(r => r.StartsAt)];

    public async Task SavePlannedRunsAsync(params IReadOnlyList<PlannedRun> runs) =>
        await store.WriteAsync(PutPlanned(Merge(await GetPlannedRunsAsync(), runs, r => r.Id)));

    /// <summary>Haalt van een trainingsplan weg wat nog moet komen. Wat gelopen is, blijft staan.</summary>
    public async Task DeleteTrainingAsync(Guid trainingId) =>
        await store.WriteAsync(PutPlanned([.. (await GetPlannedRunsAsync()).Where(r => r.Training?.Id != trainingId || r.IsDone)]));

    public async Task<IReadOnlyList<Shoe>> GetShoesAsync() =>
        [.. (await store.GetAsync(Settings, ShoesKey, Json.ShoeArray) ?? []).OrderBy(s => s.IsRetired).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];

    public async Task SaveShoeAsync(Shoe shoe) => await store.WriteAsync(PutShoes(Merge(await GetShoesAsync(), [shoe], s => s.Id)));

    /// <summary>De loopjes blijven; alleen staan er geen schoenen meer bij.</summary>
    public async Task DeleteShoeAsync(Guid id) =>
        await store.WriteAsync(PutShoes([.. (await GetShoesAsync()).Where(s => s.Id != id)]));

    public async Task DeletePlannedRunAsync(Guid id) =>
        await store.WriteAsync(PutPlanned([.. (await GetPlannedRunsAsync()).Where(r => r.Id != id)]));

    /// <summary>De bewaarde omgevingen. Niet in de back-up: de kaart zelf past daar niet in, en is zo weer opgehaald.</summary>
    public async Task<IReadOnlyList<OfflineArea>> GetOfflineAreasAsync() =>
        await store.GetAsync(Settings, OfflineKey, Json.OfflineAreaArray) ?? [];

    public Task SaveOfflineAreasAsync(IReadOnlyList<OfflineArea> areas) =>
        store.WriteAsync(StoreChange.Put(Settings, OfflineKey, areas.ToArray(), Json.OfflineAreaArray));

    public Task<RecordingDraft?> GetDraftAsync() => store.GetAsync(Settings, DraftKey, Json.RecordingDraft);

    public Task SaveDraftAsync(RecordingDraft draft) =>
        store.WriteAsync(StoreChange.Put(Settings, DraftKey, draft, Json.RecordingDraft));

    public Task DeleteDraftAsync() => store.WriteAsync(StoreChange.Delete(Settings, DraftKey));

    public async Task<Backup> ExportAsync()
    {
        var activities = await GetActivitiesAsync();
        var routes = await GetRoutesAsync();
        var tracks = new Dictionary<Guid, string>();
        foreach (var id in activities.Where(a => a.HasTrack).Select(a => a.Id).Concat(routes.Where(r => r.HasTrack).Select(r => r.Id)))
        {
            if (await store.GetTextAsync(Tracks, id.ToString()) is { } text)
            {
                tracks[id] = text;
            }
        }

        return new Backup
        {
            ExportedAt = time.GetLocalNow(),
            Activities = activities,
            Routes = routes,
            Plans = await GetPlansAsync(),
            PlannedRuns = await GetPlannedRunsAsync(),
            Shoes = await GetShoesAsync(),
            Tracks = tracks,
        };
    }

    /// <summary>Voegt een back-up samen met wat er al staat; hetzelfde item wordt overschreven, de rest blijft.</summary>
    public async Task ImportAsync(Backup backup)
    {
        await store.WriteAsync(
        [
            .. backup.Activities.Select(PutActivity),
            .. backup.Routes.Select(r => StoreChange.Put(Routes, r.Id.ToString(), r, Json.SavedRoute)),
            .. backup.Tracks.Select(t => new StoreChange(Tracks, t.Key.ToString(), t.Value)),
            PutPlans(Merge(await GetPlansAsync(), backup.Plans, p => p.Id)),
            PutPlanned(Merge(await GetPlannedRunsAsync(), backup.PlannedRuns, r => r.Id)),
            PutShoes(Merge(await GetShoesAsync(), backup.Shoes, s => s.Id)),
        ]);
        _activities = null;
    }

    public async Task ClearAsync()
    {
        await store.ClearAsync();
        _activities = null;
    }

    public Task<bool> PersistAsync() => store.PersistAsync();

    [JSInvokable]
    public void OnChangedElsewhere() => _activities = null;

    public void Dispose() => _self?.Dispose();

    private async Task<IReadOnlyList<Activity>> LoadActivitiesAsync()
    {
        if (_self is null)
        {
            // Eerst luisteren en dan pas lezen, anders kan er net iets tussendoor glippen.
            _self = DotNetObjectReference.Create(this);
            await store.ListenAsync(_self);
        }

        return Newest(await store.GetAllAsync(Activities, Json.ActivityArray));
    }

    /// <summary>Werkt de lijst in het geheugen bij, nadat het bewaren is gelukt.</summary>
    private async Task RememberAsync(Guid id, Activity? activity)
    {
        if (_activities is { } known)
        {
            var others = (await known).Where(a => a.Id != id);
            _activities = Task.FromResult(Newest(activity is null ? others : others.Append(activity)));
        }
    }

    private static IReadOnlyList<Activity> Newest(IEnumerable<Activity> activities) => [.. activities.OrderByDescending(a => a.StartedAt)];

    private async Task<IReadOnlyList<StoreChange>> TickOffAsync(Activity activity, Guid? plannedRunId)
    {
        var planned = await GetPlannedRunsAsync();
        return (planned.FirstOrDefault(r => r.Id == plannedRunId) ?? PlannedRun.Match(planned, activity.StartedAt)) is { } run
            ? [PutPlanned(Merge(planned, [run with { ActivityId = activity.Id }], r => r.Id))]
            : [];
    }

    private static StoreChange PutActivity(Activity activity) => StoreChange.Put(Activities, activity.Id.ToString(), activity, Json.Activity);

    private static StoreChange PutPlans(IntervalPlan[] plans) => StoreChange.Put(Settings, PlansKey, plans, Json.IntervalPlanArray);

    private static StoreChange PutPlanned(PlannedRun[] runs) => StoreChange.Put(Settings, PlannedKey, runs, Json.PlannedRunArray);

    private static StoreChange PutShoes(Shoe[] shoes) => StoreChange.Put(Settings, ShoesKey, shoes, Json.ShoeArray);

    private static T[] Merge<T>(IEnumerable<T> existing, IReadOnlyList<T> added, Func<T, Guid> id) =>
        [.. existing.Where(e => added.All(a => id(a) != id(e))), .. added];

    private static StoreChange[] WithTrack(StoreChange item, Guid id, Track? track) =>
        track is null ? [item] : [item, new StoreChange(Tracks, id.ToString(), TrackCodec.Encode(track))];
}
