using RunnersApp.Core.Activities;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Planning;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

public sealed class RunnersData(LocalStore store, TimeProvider time)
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

    private static readonly RunnersJsonContext Json = RunnersJsonContext.Default;

    public DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    public async Task<IReadOnlyList<Activity>> GetActivitiesAsync() =>
        [.. (await store.GetAllAsync(Activities, Json.Activity)).OrderByDescending(a => a.StartedAt)];

    public Task<Activity?> GetActivityAsync(Guid id) => store.GetAsync(Activities, id.ToString(), Json.Activity);

    public Task SaveActivityAsync(Activity activity, Track? track = null) =>
        store.WriteAsync(WithTrack(StoreChange.Put(Activities, activity.Id.ToString(), activity, Json.Activity), activity.Id, track));

    /// <summary>Bewaart de opname en ruimt in dezelfde stap het concept op, zodat er nooit iets tussenuit valt.</summary>
    public Task SaveRecordingAsync(Activity activity, Track track) =>
        store.WriteAsync(
        [
            .. WithTrack(StoreChange.Put(Activities, activity.Id.ToString(), activity, Json.Activity), activity.Id, track),
            StoreChange.Delete(Settings, DraftKey),
        ]);

    public Task DeleteActivityAsync(Guid id) =>
        store.WriteAsync(StoreChange.Delete(Activities, id.ToString()), StoreChange.Delete(Tracks, id.ToString()));

    public async Task<IReadOnlyList<SavedRoute>> GetRoutesAsync() =>
        [.. (await store.GetAllAsync(Routes, Json.SavedRoute)).OrderByDescending(r => r.CreatedAt)];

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

    public async Task SavePlannedRunAsync(PlannedRun run) =>
        await store.WriteAsync(PutPlanned(Merge(await GetPlannedRunsAsync(), [run], r => r.Id)));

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
            Tracks = tracks,
        };
    }

    /// <summary>Voegt een back-up samen met wat er al staat; hetzelfde item wordt overschreven, de rest blijft.</summary>
    public async Task ImportAsync(Backup backup) =>
        await store.WriteAsync(
        [
            .. backup.Activities.Select(a => StoreChange.Put(Activities, a.Id.ToString(), a, Json.Activity)),
            .. backup.Routes.Select(r => StoreChange.Put(Routes, r.Id.ToString(), r, Json.SavedRoute)),
            .. backup.Tracks.Select(t => new StoreChange(Tracks, t.Key.ToString(), t.Value)),
            PutPlans(Merge(await GetPlansAsync(), backup.Plans, p => p.Id)),
            PutPlanned(Merge(await GetPlannedRunsAsync(), backup.PlannedRuns, r => r.Id)),
        ]);

    public Task ClearAsync() => store.ClearAsync();

    public Task<bool> PersistAsync() => store.PersistAsync();

    private static StoreChange PutPlans(IntervalPlan[] plans) => StoreChange.Put(Settings, PlansKey, plans, Json.IntervalPlanArray);

    private static StoreChange PutPlanned(PlannedRun[] runs) => StoreChange.Put(Settings, PlannedKey, runs, Json.PlannedRunArray);

    private static T[] Merge<T>(IEnumerable<T> existing, IReadOnlyList<T> added, Func<T, Guid> id) =>
        [.. existing.Where(e => added.All(a => id(a) != id(e))), .. added];

    private static StoreChange[] WithTrack(StoreChange item, Guid id, Track? track) =>
        track is null ? [item] : [item, new StoreChange(Tracks, id.ToString(), TrackCodec.Encode(track))];
}
