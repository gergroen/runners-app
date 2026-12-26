using RunnersApp.Core.Tracks;
using RunnersApp.Core.Weather;

namespace RunnersApp.Web.Services;

public sealed record WeatherReport(WeatherForecast Forecast, DateTimeOffset FetchedAt);

/// <summary>
/// Haalt het weer op bij Open-Meteo, alleen als de loper dat heeft aangezet. De weerdienst krijgt een plek
/// op ongeveer een kilometer. Alles staat alleen in het geheugen: een oude verwachting is niets waard.
/// </summary>
public sealed class LocalWeather(HttpClient http, RunnersData data, TimeProvider time)
{
    /// <summary>Hoe ver vooruit de app kijkt.</summary>
    public const int HoursAhead = 6;

    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

    private readonly Dictionary<TrackPoint, Known> _places = [];
    private readonly HashSet<TrackPoint> _loading = [];

    /// <summary>Er is nieuw weer, of het is aan- of uitgezet.</summary>
    public event Action? Changed;

    /// <summary>Of de loper het weer wil zien; <c>null</c> zolang dat nog niet gelezen is.</summary>
    public bool? IsOn { get; private set; }

    /// <summary>Het weer op een plek, of <c>null</c> als er geen verwachting is voor de hele komende periode.</summary>
    public WeatherReport? For(TrackPoint place) =>
        IsOn == true && _places.GetValueOrDefault(OpenMeteo.Blur(place)) is { Report: { } report } && IsUsable(report.Forecast) ? report : null;

    /// <summary>Waarom er geen weer is.</summary>
    public string? ProblemAt(TrackPoint place) => _places.GetValueOrDefault(OpenMeteo.Blur(place))?.Problem;

    public async Task TurnAsync(bool on)
    {
        await data.UpdateSettingsAsync(s => s with { ShowWeather = on });
        await ReadSettingAsync();
    }

    /// <summary>Haalt het weer op als dat nodig is. Lukt het niet, dan blijft een bruikbare verwachting staan.</summary>
    /// <param name="place">Om welke plek het gaat.</param>
    /// <param name="now">Ook als het net mislukt is.</param>
    public async Task RefreshAsync(TrackPoint place, bool now = false)
    {
        place = OpenMeteo.Blur(place);
        await ReadSettingAsync();
        var known = _places.GetValueOrDefault(place);
        if (IsOn != true || !(now || IsNeeded(known)) || !_loading.Add(place))
        {
            return;
        }

        try
        {
            var forecast = OpenMeteo.Read(await http.GetByteArrayAsync(OpenMeteo.Url(place)));
            known = IsUsable(forecast)
                ? new Known(new WeatherReport(forecast, time.GetUtcNow()), null, time.GetUtcNow())
                : new Known(null, "De verwachting past niet bij de tijd op dit apparaat. Kijk of de klok goed staat.", time.GetUtcNow());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            known = new Known(known?.Report, "Het weer is nu niet op te halen. Kijk of je internet hebt.", time.GetUtcNow());
        }
        catch (WeatherException e)
        {
            known = new Known(known?.Report, e.Message, time.GetUtcNow());
        }
        finally
        {
            _loading.Remove(place);
        }

        _places[place] = known;
        Changed?.Invoke();
    }

    private bool IsNeeded(Known? known) =>
        known is null
        || (time.GetUtcNow() - known.TriedAt >= RetryAfter
            && (known.Report is not { } report || time.GetUtcNow() - report.FetchedAt >= MaxAge || !IsUsable(report.Forecast)));

    private bool IsUsable(WeatherForecast forecast) => forecast.Covers(time.GetUtcNow(), time.GetUtcNow().AddHours(HoursAhead));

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
            _places.Clear();
        }

        Changed?.Invoke();
    }

    private sealed record Known(WeatherReport? Report, string? Problem, DateTimeOffset TriedAt);
}
