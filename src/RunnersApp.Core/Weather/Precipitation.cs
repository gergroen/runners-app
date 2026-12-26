using RunnersApp.Core.Formatting;

namespace RunnersApp.Core.Weather;

/// <param name="WaterMillimeters">Alles wat er valt, als water: regen en gesmolten sneeuw samen.</param>
/// <param name="SnowCentimeters">Hoeveel sneeuw daarvan komt te liggen.</param>
public readonly record struct Precipitation(double WaterMillimeters, double SnowCentimeters)
{
    /// <summary>Zo rekent Open-Meteo: 7 centimeter sneeuw is 10 millimeter water.</summary>
    private const double SnowPerWater = 0.7;

    /// <summary>Kleiner verschil tussen water en sneeuw komt van het afronden, niet van regen.</summary>
    private const double SmallestRainWithSnow = 0.1;

    public bool IsDry => !HasRain && !HasSnow;

    public bool HasSnow => SnowCentimeters > 0;

    public bool HasRain => RainMillimeters > (HasSnow ? SmallestRainWithSnow : 0);

    public double RainMillimeters => Math.Max(0, WaterMillimeters - (SnowCentimeters / SnowPerWater));

    /// <summary>Bijvoorbeeld 1,4 mm regen en 0,5 cm sneeuw.</summary>
    public string Describe() => (HasRain, HasSnow) switch
    {
        (true, true) => $"{InWords(RainMillimeters, "mm")} regen en {InWords(SnowCentimeters, "cm")} sneeuw",
        (true, false) => $"{InWords(RainMillimeters, "mm")} regen",
        (false, true) => $"{InWords(SnowCentimeters, "cm")} sneeuw",
        _ => "droog",
    };

    /// <summary>Een hoeveelheid die nooit op nul uitkomt als er wel iets valt.</summary>
    public static string Amount(double value, string unit) =>
        IsTrace(value) ? $"<0,1 {unit}" : $"{Dutch.Number(value, value > 0 ? 1 : 0)} {unit}";

    private static string InWords(double value, string unit) => IsTrace(value) ? $"minder dan 0,1 {unit}" : Amount(value, unit);

    private static bool IsTrace(double value) => value > 0 && Math.Round(value, 1) < 0.1;
}
