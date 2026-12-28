using System.Globalization;

namespace RunnersApp.Core.Formatting;

/// <summary>Wat de stem zegt tijdens het lopen. Voluit: een telefoon leest 5:32 anders voor als een kloktijd.</summary>
public static class Spoken
{
    /// <summary>Bijvoorbeeld: 5 kilometer. Laatste kilometer: 5 minuten 32. Totaal: 27 minuten 40.</summary>
    /// <param name="number">De kilometer die net vol is.</param>
    /// <param name="last">Hoe lang die kilometer duurde.</param>
    /// <param name="total">De hele looptijd.</param>
    public static string Kilometer(int number, TimeSpan last, TimeSpan total) => string.Create(
        CultureInfo.InvariantCulture,
        $"{number} kilometer. {(number == 1 ? $"In {Duration(last)}." : $"Laatste kilometer: {Duration(last)}. Totaal: {Duration(total)}.")}");

    public static string Duration(TimeSpan duration)
    {
        var total = (long)Math.Floor(duration.TotalSeconds);
        var (hours, minutes, seconds) = (total / 3600, total / 60 % 60, total % 60);
        IEnumerable<string?> parts =
        [
            hours == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{hours} uur"),
            minutes == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{minutes} {(minutes == 1 ? "minuut" : "minuten")}"),

            // Met minuten ervoor is het getal genoeg, net zoals een mens het zegt.
            seconds == 0 && total > 0 ? null
                : string.Create(CultureInfo.InvariantCulture, $"{seconds}{(total < 60 ? seconds == 1 ? " seconde" : " seconden" : "")}"),
        ];
        return string.Join(' ', parts.Where(p => p is not null));
    }
}
