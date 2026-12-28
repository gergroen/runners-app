using System.Globalization;
using RunnersApp.Core.Storage;

namespace RunnersApp.Web.Services;

/// <summary>De back-up als bestand, en onthouden wanneer de laatste gemaakt is.</summary>
public sealed class BackupFile(RunnersData data, Device device, TimeProvider time)
{
    public async Task<Backup> DownloadAsync()
    {
        var backup = await data.ExportAsync();
        await device.DownloadAsync(
            $"runners-app-{data.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.json",
            "application/json",
            backup.ToJson());
        await RememberAsync(backup.ExportedAt, backup.Activities.Count);
        return backup;
    }

    /// <exception cref="FormatException">Het bestand is geen bruikbare back-up; de melding is voor de gebruiker.</exception>
    public async Task<Backup> RestoreAsync(string json)
    {
        var backup = Backup.Parse(json);
        await data.ImportAsync(backup);

        // Wat hierin zit, is al veilig; daar hoeft de app niet meteen weer om te vragen.
        await RememberAsync(backup.ExportedAt, backup.Activities.Count);
        return backup;
    }

    /// <summary>De loper wil nu geen back-up maken.</summary>
    public Task PostponeAsync() => data.UpdateSettingsAsync(s => s with { BackupAskedAt = time.GetLocalNow() });

    private Task<AppSettings> RememberAsync(DateTimeOffset madeAt, int runs) =>
        data.UpdateSettingsAsync(s => s with { BackedUpAt = madeAt, BackedUpRuns = runs, BackupAskedAt = time.GetLocalNow() });
}
