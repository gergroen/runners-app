namespace RunnersApp.Core.Weather;

/// <param name="MetersPerSecond">Snelheid op 10 meter hoogte.</param>
/// <param name="Degrees">Waar de wind vandaan komt: 0 is noord, 90 is oost.</param>
public readonly record struct Wind(double MetersPerSecond, double Degrees)
{
    // De ondergrens van windkracht 1 tot en met 12 volgens Beaufort.
    private static readonly double[] Limits = [0.3, 1.6, 3.4, 5.5, 8.0, 10.8, 13.9, 17.2, 20.8, 24.5, 28.5, 32.7];

    private static readonly string[] ShortNames = ["N", "NO", "O", "ZO", "Z", "ZW", "W", "NW"];

    private static readonly string[] Names = ["noorden", "noordoosten", "oosten", "zuidoosten", "zuiden", "zuidwesten", "westen", "noordwesten"];

    /// <summary>Windkracht volgens Beaufort, van 0 tot en met 12.</summary>
    public int Force
    {
        get
        {
            var speed = MetersPerSecond;
            return Limits.Count(limit => speed >= limit);
        }
    }

    /// <summary>Bijvoorbeeld ZW.</summary>
    public string Direction => ShortNames[Sector];

    public string Describe() => Force == 0
        ? "windstil"
        : $"wind uit het {Names[Sector]}, kracht {Force} ({Strength})";

    private int Sector => (int)Math.Round((((Degrees % 360) + 360) % 360) / 45, MidpointRounding.AwayFromZero) % 8;

    private string Strength => Force switch
    {
        <= 2 => "zwak",
        <= 4 => "matig",
        5 => "vrij krachtig",
        6 => "krachtig",
        7 => "hard",
        8 => "stormachtig",
        9 => "storm",
        10 => "zware storm",
        11 => "zeer zware storm",
        _ => "orkaan",
    };
}
