using RunnersApp.Core.Tracks;
using RunnersApp.Core.Weather;

namespace RunnersApp.Web.Services;

public sealed record WeatherReport<TForecast>(TForecast Forecast, DateTimeOffset FetchedAt);

/// <summary>
/// Haalt het weer op bij Open-Meteo, alleen als de loper dat heeft aangezet. De weerdienst krijgt een plek
/// op ongeveer een kilometer. Alles staat alleen in het geheugen: een oude verwachting is niets waard.
/// </summary>
public sealed class LocalWeather(HttpClient http, RunnersData data, TimeProvider time)
{
    /// <summary>Hoe ver vooruit de app kijkt voor een loop die nu begint.</summary>
    public const int HoursAhead = 6;

    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

    private readonly Shelf<WeatherForecast> _now =
        new(OpenMeteo.Url, OpenMeteo.Read, (forecast, now) => forecast.Covers(now, now.AddHours(HoursAhead)));

    // Een dag speling: tot dan blijft hij zonder internet bruikbaar.
    private readonly Shelf<LongForecast> _long =
        new(OpenMeteo.LongUrl, OpenMeteo.ReadLong, (forecast, now) => forecast.Covers(now, now.AddDays(LongForecast.DaysAhead - 1)));

    /// <summary>Er is nieuw weer, of het is aan- of uitgezet.</summary>
    public event Action? Changed;

    /// <summary>Of de loper het weer wil zien; <c>null</c> zolang dat nog niet gelezen is.</summary>
    public bool? IsOn { get; private set; }

    /// <summary>Het weer op een plek, of <c>null</c> als er geen verwachting is voor de hele komende periode.</summary>
    public WeatherReport<WeatherForecast>? For(TrackPoint place) => Find(_now, place);

    /// <summary>De verwachting voor de komende twee weken, voor een geplande loop.</summary>
    public WeatherReport<LongForecast>? LongFor(TrackPoint place) => Find(_long, place);

    /// <summary>Waarom er geen weer is.</summary>
    public string? ProblemAt(TrackPoint place) => _now.Places.GetValueOrDefault(OpenMeteo.Blur(place))?.Problem;

    /// <summary>Waarom er geen verwachting voor de komende twee weken is.</summary>
    public string? LongProblemAt(TrackPoint place) => _long.Places.GetValueOrDefault(OpenMeteo.Blur(place))?.Problem;

    public async Task TurnAsync(bool on)
    {
        await data.UpdateSettingsAsync(s => s with { ShowWeather = on });
        await ReadSettingAsync();
    }

    /// <summary>Haalt het weer op als dat nodig is. Lukt het niet, dan blijft een bruikbare verwachting staan.</summary>
    /// <param name="place">Om welke plek het gaat.</param>
    /// <param name="now">Ook als het net mislukt is.</param>
    public Task RefreshAsync(TrackPoint place, bool now = false) => RefreshAsync(_now, place, now);

    /// <summary>Hetzelfde voor de komende twee weken.</summary>
    public Task RefreshLongAsync(TrackPoint place, bool now = false) => RefreshAsync(_long, place, now);

    /// <summary>Kijkt of het weer aan staat; dat kan ook bij Instellingen veranderd zijn.</summary>
    public async Task ReadSettingAsync()
    {
        var isOn = (await data.GetSettingsAsync()).ShowWeather;
        if (isOn == IsOn)
        {
            return;
        }

        IsOn = isOn;
        if (!isOn)
        {
            _now.Places.Clear();
            _long.Places.Clear();
        }

        Changed?.Invoke();
    }

    private WeatherReport<T>? Find<T>(Shelf<T> shelf, TrackPoint place) =>
        IsOn == true && shelf.Places.GetValueOrDefault(OpenMeteo.Blur(place)) is { Report: { } report } && shelf.IsUsable(report.Forecast, time.GetUtcNow())
            ? report
            : null;

    private async Task RefreshAsync<T>(Shelf<T> shelf, TrackPoint place, bool now)
    {
        place = OpenMeteo.Blur(place);
        await ReadSettingAsync();
        var known = shelf.Places.GetValueOrDefault(place);
        if (IsOn != true || !(now || IsNeeded(shelf, known)) || !shelf.Loading.Add(place))
        {
            return;
        }

        try
        {
            var forecast = shelf.Read(await http.GetByteArrayAsync(shelf.Url(place)));
            known = shelf.IsUsable(forecast, time.GetUtcNow())
                ? new Known<T>(new WeatherReport<T>(forecast, time.GetUtcNow()), null, time.GetUtcNow())
                : new Known<T>(null, "De verwachting past niet bij de tijd op dit apparaat. Kijk of de klok goed staat.", time.GetUtcNow());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            known = new Known<T>(known?.Report, "Het weer is nu niet op te halen. Kijk of je internet hebt.", time.GetUtcNow());
        }
        catch (WeatherException e)
        {
            known = new Known<T>(known?.Report, e.Message, time.GetUtcNow());
        }
        finally
        {
            shelf.Loading.Remove(place);
        }

        shelf.Places[place] = known;
        Changed?.Invoke();
    }

    private bool IsNeeded<T>(Shelf<T> shelf, Known<T>? known) =>
        known is null
        || (time.GetUtcNow() - known.TriedAt >= RetryAfter
            && (known.Report is not { } report || time.GetUtcNow() - report.FetchedAt >= MaxAge || !shelf.IsUsable(report.Forecast, time.GetUtcNow())));

    private sealed record Known<T>(WeatherReport<T>? Report, string? Problem, DateTimeOffset TriedAt);

    /// <summary>Een soort verwachting: hoe je hem opvraagt en leest, en wat er van elke plek bekend is.</summary>
    private sealed record Shelf<T>(Func<TrackPoint, string> Url, Func<ReadOnlyMemory<byte>, T> Read, Func<T, DateTimeOffset, bool> IsUsable)
    {
        public Dictionary<TrackPoint, Known<T>> Places { get; } = [];

        public HashSet<TrackPoint> Loading { get; } = [];
    }
}
