using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace RunnersApp.Core.Routes;

public enum RouteProvider
{
    Other,
    Afstandmeten,
    RunnerMaps,
}

/// <summary>
/// Een route op afstandmeten.nl of RunnerMaps. Het adres wordt altijd opnieuw opgebouwd uit het
/// routenummer, zodat geplakte tekst nooit naar een andere site kan verwijzen.
/// </summary>
public sealed partial record RouteLink(RouteProvider Provider, string RouteId)
{
    public string Url => Provider switch
    {
        RouteProvider.Afstandmeten => $"https://www.afstandmeten.nl/index.php?id={RouteId}",
        RouteProvider.RunnerMaps => $"https://www.runnermaps.nl/route/{RouteId}",
        _ => throw new InvalidOperationException("Onbekende routesite."),
    };

    /// <summary>Zoekt een routelink in geplakte of gedeelde tekst.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out RouteLink? link)
    {
        link = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (RunnerMapsPattern().Match(text) is { Success: true } runnerMaps)
        {
            link = new RouteLink(RouteProvider.RunnerMaps, runnerMaps.Groups["id"].Value);
        }
        else if (AfstandmetenPattern().Match(text) is { Success: true } afstandmeten)
        {
            link = new RouteLink(RouteProvider.Afstandmeten, afstandmeten.Groups["id"].Value);
        }

        return link is not null;
    }

    [GeneratedRegex(@"(?<![\w.@/-])(?:https?://)?(?:www\.)?runnermaps\.nl/route/(?<id>[0-9]{1,12})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RunnerMapsPattern();

    [GeneratedRegex(@"(?<![\w.@/-])(?:https?://)?(?:www\.)?afstandmeten\.nl/(?:index\.php)?\?(?:[^\s#]*&)?id=(?<id>[0-9]{1,12})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AfstandmetenPattern();
}

/// <summary>Wat de app over een routesite weet: waar je tekent, exporteert en uploadt.</summary>
public sealed record RouteSite(RouteProvider Provider, string Name, string HomeUrl, string UploadUrl, string ExportHelp, string UploadHelp)
{
    public static IReadOnlyList<RouteSite> All { get; } =
    [
        new(
            RouteProvider.Afstandmeten,
            "afstandmeten.nl",
            "https://www.afstandmeten.nl/",
            "https://www.afstandmeten.nl/index.php?cat=importfile",
            "Open de route, kies Export en bewaar hem als GPX.",
            "Kies het GPX-bestand op de pagina Importeren."),
        new(
            RouteProvider.RunnerMaps,
            "RunnerMaps",
            "https://www.runnermaps.nl/",
            "https://www.runnermaps.nl/upload",
            "Open de route en tik op het exporticoon (vierkant met pijl) in het routevak.",
            "Log in bij RunnerMaps en kies het GPX-bestand op de uploadpagina."),
    ];

    public static RouteSite? Find(RouteProvider provider) => All.FirstOrDefault(s => s.Provider == provider);
}
