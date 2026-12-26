using RunnersApp.Core.Formatting;
using RunnersApp.Core.Weather;

namespace RunnersApp.Core.Planning;

/// <summary>
/// Wat je aantrekt, naar hoe koud het aanvoelt. De grenzen liggen tussen wat hardloopmerken en winkels
/// aanraden; het zijn vuistregels, want de een heeft het sneller koud dan de ander.
/// </summary>
/// <param name="Wear">Wat je draagt, van onder naar boven.</param>
/// <param name="Tips">Waar je verder aan denkt.</param>
public sealed record ClothingAdvice(IReadOnlyList<string> Wear, IReadOnlyList<string> Tips)
{
    private const double WetMillimeters = 0.5;
    private const int Windy = 5;

    /// <summary>Vanaf deze zonkracht verbrandt een gemiddelde huid tijdens een loop.</summary>
    private const double StrongSun = 3;

    public string Summary
    {
        get
        {
            var text = string.Join(", ", Wear);
            return char.ToUpperInvariant(text[0]) + text[1..];
        }
    }

    public static ClothingAdvice For(RunWeather weather)
    {
        var feel = weather.FeelsLike;
        var isWet = weather.Precipitation.WaterMillimeters >= WetMillimeters || weather.Precipitation.HasSnow;
        var isWindy = weather.Wind.Force >= Windy;
        var isSunny = Math.Round(weather.UvIndex) >= StrongSun;
        var jacket = isWet ? "waterdicht jack" : isWindy ? "winddicht jack" : null;
        List<string> wear = feel switch
        {
            >= 20 => ["korte broek", "singlet of dun shirt"],
            >= 12 => ["korte broek", "shirt met korte mouwen"],
            >= 7 => ["korte of driekwart broek", "shirt met lange mouwen"],
            >= 2 => ["lange hardloopbroek", "shirt met lange mouwen"],
            >= -4 => ["lange hardloopbroek", "thermoshirt"],
            _ => ["warme hardloopbroek", "thermoshirt", "warm shirt"],
        };

        // Boven de 18 graden zweet je in een jack natter dan van de regen.
        if (feel < 2 || (jacket is not null && feel < (isWet ? 18 : 12)))
        {
            wear.Add(jacket ?? "hardloopjack");
        }

        wear.AddRange(feel switch
        {
            >= 7 => [],
            >= 2 => ["dunne handschoenen"],
            >= -4 => ["handschoenen", "muts of hoofdband"],
            _ => (string[])["dikke handschoenen", "muts", "nekwarmer"],
        });
        if (feel >= 7 && (isSunny || (isWet && feel >= 12)))
        {
            wear.Add("pet");
        }

        List<string> tips = [];
        if (feel < 15)
        {
            tips.Add("Al lopend krijg je het warm. Heb je het bij de start een beetje fris, dan zit je goed.");
        }

        if (weather.Temperature <= 2 || weather.Precipitation.HasSnow)
        {
            tips.Add("Het kan glad zijn. Draag schoenen met goede grip.");
        }

        if (isSunny)
        {
            tips.Add($"Smeer je in: de zonkracht is {Dutch.Number(weather.UvIndex)}.");
        }

        if (feel >= 25)
        {
            tips.Add("Neem water mee en loop rustiger dan normaal.");
        }

        return new ClothingAdvice(wear, tips);
    }
}
