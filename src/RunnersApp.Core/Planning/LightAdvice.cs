using RunnersApp.Core.Formatting;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Planning;

public enum LightLevel
{
    Day,
    Dusk,
    Dark,
}

/// <summary>Of je licht nodig hebt, uit de stand van de zon tijdens de loop.</summary>
/// <param name="Level">Het donkerste moment van de loop.</param>
/// <param name="Summary">Het advies in een zin.</param>
/// <param name="Sunrise">Zonsopkomst op de dag van de loop.</param>
/// <param name="Sunset">Zonsondergang op de dag van de loop.</param>
public sealed record LightAdvice(LightLevel Level, string Summary, DateTimeOffset? Sunrise, DateTimeOffset? Sunset)
{
    /// <summary>Loopt de loop uit, dan is het zo dicht bij zonsondergang al schemerig.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(30);

    public static LightAdvice For(TrackPoint place, DateTimeOffset from, DateTimeOffset to, bool isFoggy = false)
    {
        var (sunrise, sunset) = Sun.Day(place, from);
        var level = Sun.Lowest(place, from, to) switch
        {
            < Sun.Dark => LightLevel.Dark,
            < Sun.Horizon => LightLevel.Dusk,
            _ => LightLevel.Day,
        };
        var summary = level switch
        {
            LightLevel.Dark => $"{WhenDark(place, from, to)}: hoofdlamp of borstlamp, reflectie en een rood lampje achterop",
            LightLevel.Dusk => "Schemer: een lampje en reflectie, zodat anderen je zien",
            _ when isFoggy => "Mist: een lampje en opvallende kleren, zodat anderen je zien",
            _ when Sun.Crossing(place, to, to + Margin, Sun.Horizon, rising: false) is { } soon => $"Het blijft net licht: de zon gaat onder om {Dutch.Time(soon)}. Neem een lampje mee",
            _ => "Geen lamp nodig: het blijft licht",
        };
        return new LightAdvice(level, summary, sunrise, sunset);
    }

    private static string WhenDark(TrackPoint place, DateTimeOffset from, DateTimeOffset to) =>
        (Sun.Height(place, from) < Sun.Dark, Sun.Height(place, to) < Sun.Dark) switch
        {
            (false, true) when Sun.Crossing(place, from, to, Sun.Dark, rising: false) is { } dusk => $"Donker vanaf {Dutch.Time(dusk)}",
            (true, false) when Sun.Crossing(place, from, to, Sun.Dark, rising: true) is { } dawn => $"Donker tot {Dutch.Time(dawn)}",
            _ => "Donker",
        };
}
