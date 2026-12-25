namespace RunnersApp.Core.Activities;

/// <summary>Hartslag in slagen per minuut.</summary>
public sealed record HeartRate(int Average, int Max)
{
    /// <summary>Vat metingen samen; waarden die geen hartslag kunnen zijn tellen niet mee.</summary>
    public static HeartRate? From(IEnumerable<double> beats)
    {
        double[] valid = [.. beats.Where(b => b is >= 30 and <= 250)];
        return valid.Length == 0 ? null : new((int)Math.Round(valid.Average()), (int)Math.Round(valid.Max()));
    }
}
