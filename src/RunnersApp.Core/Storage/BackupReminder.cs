using RunnersApp.Core.Formatting;

namespace RunnersApp.Core.Storage;

/// <summary>
/// Wanneer het tijd is voor een back-up. Alles staat alleen op het apparaat, en Safari wist de gegevens van een
/// site die een week niet is gebruikt.
/// </summary>
public static class BackupReminder
{
    /// <summary>Zoveel nieuwe loopjes zijn de moeite waard.</summary>
    private const int MinNewRuns = 3;

    private static readonly TimeSpan Every = TimeSpan.FromDays(14);

    /// <returns>Wat er sinds de laatste back-up bij kwam, of <c>null</c> als er niets hoeft.</returns>
    public static string? For(AppSettings settings, int runs, DateTimeOffset now)
    {
        var added = runs - settings.BackedUpRuns;
        return added < MinNewRuns || now - settings.BackupAskedAt < Every ? null
            : settings.BackedUpAt is { } last ? $"{Dutch.Count(added, "nieuwe loop", "nieuwe loopjes")} sinds je back-up van {Dutch.Date(DateOnly.FromDateTime(last.DateTime), DateOnly.FromDateTime(now.DateTime))}."
            : $"Je hebt {Dutch.Count(runs, "loop", "loopjes")} en nog geen back-up.";
    }
}
