using Microsoft.AspNetCore.Components;
using RunnersApp.Core.Tracks;
using RunnersApp.Core.Weather;
using RunnersApp.Web.Services;

namespace RunnersApp.Web.Components;

/// <summary>Basis voor alles wat het weer op een plek toont: haalt het op en houdt het bij de tijd.</summary>
public abstract class WeatherView : ComponentBase, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private Timer? _timer;
    private TrackPoint? _asked;

    [Inject]
    protected LocalWeather Weather { get; set; } = null!;

    [Inject]
    protected TimeProvider Time { get; set; } = null!;

    /// <summary>De startlocatie, of <c>null</c> als die niet bekend is.</summary>
    [Parameter]
    public TrackPoint? Place { get; set; }

    /// <summary>De plek waar het om gaat.</summary>
    protected virtual TrackPoint? Spot => Place;

    protected WeatherReport<WeatherForecast>? Report => Spot is { } spot ? Weather.For(spot) : null;

    protected DateTimeOffset Now => Time.GetUtcNow();

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            Weather.Changed -= Redraw;
            _timer?.Dispose();
        }
    }

    protected override void OnInitialized()
    {
        Weather.Changed += Redraw;
        _timer = new Timer(_ => _ = InvokeAsync(UpdateAsync), null, Interval, Interval);
    }

    protected override async Task OnParametersSetAsync()
    {
        if (Spot != _asked)
        {
            _asked = Spot;
            await LoadAsync();
        }
    }

    protected Task LoadAsync(bool now = false) => Spot is { } spot ? Weather.RefreshAsync(spot, now) : Task.CompletedTask;

    private void Redraw() => _ = InvokeAsync(StateHasChanged);

    private async Task UpdateAsync()
    {
        await LoadAsync();
        StateHasChanged();
    }
}
