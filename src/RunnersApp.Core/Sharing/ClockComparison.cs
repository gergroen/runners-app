namespace RunnersApp.Core.Sharing;

/// <summary>
/// Vergelijkt de klok van een telefoon met die van een server die alleen hele seconden doorgeeft. Elk
/// antwoord zegt tussen welke grenzen het verschil ligt. Door kort na elkaar te vragen valt er een
/// omslag van de seconde tussen, en dan liggen die grenzen dicht bij elkaar.
/// </summary>
public sealed class ClockComparison
{
    private const double PreciseSeconds = 0.35;

    private double _least = double.NegativeInfinity;
    private double _most = double.PositiveInfinity;

    public bool IsPrecise => _most - _least < PreciseSeconds;

    /// <summary>Hoeveel de telefoon achterloopt. Nul als zijn klok bij alle antwoorden past.</summary>
    public TimeSpan Behind =>
        double.IsInfinity(_least) || (_least <= 0 && _most >= 0) ? TimeSpan.Zero : TimeSpan.FromSeconds((_least + _most) / 2);

    /// <param name="sent">Moment van vragen, op de telefoon.</param>
    /// <param name="received">Moment van het antwoord, op de telefoon.</param>
    /// <param name="server">De tijd in het antwoord, afgekapt op hele seconden.</param>
    public void Add(DateTimeOffset sent, DateTimeOffset received, DateTimeOffset server)
    {
        _least = Math.Max(_least, (server - received).TotalSeconds);
        _most = Math.Min(_most, (server - sent).TotalSeconds + 1);
    }
}
