namespace RunnersApp.Core.Activities;

/// <summary>Hartslag in slagen per minuut.</summary>
public sealed record HeartRate(int Average, int Max)
{
    public const int Lowest = 30;
    public const int Highest = 250;

    /// <summary>Een losse meting, of <c>null</c> als het geen hartslag kan zijn.</summary>
    public static int? Beat(double? value) => value is >= Lowest and <= Highest ? (int)Math.Round(value.Value) : null;

    /// <summary>Vat metingen samen; waarden die geen hartslag kunnen zijn tellen niet mee.</summary>
    public static HeartRate? From(IEnumerable<double> beats)
    {
        double[] valid = [.. beats.Where(b => b is >= Lowest and <= Highest)];
        return valid.Length == 0 ? null : new((int)Math.Round(valid.Average()), (int)Math.Round(valid.Max()));
    }
}
