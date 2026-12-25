# Runners App

Gratis hardloopapp die ook zonder internet werkt. Je activiteiten, routes en records staan alleen op je eigen apparaat: er is geen account, geen server en geen tracking.

**App:** https://gergroen.github.io/runners-app/

## Wat kan het

- Lopen opnemen met GPS, GPX-bestanden importeren of een loop zelf invoeren
- Kaart, tempo per kilometer, hoogtemeters en persoonlijke records (1 km tot en met de marathon)
- Statistieken per week, maand en jaar
- Activiteiten, records en statistieken delen als link of afbeelding
- Routes van afstandmeten.nl en RunnerMaps bewaren voor onderweg, en eigen GPX daarheen brengen
- Back-up maken en terugzetten, ook om naar een ander apparaat te gaan

### Koppeling met afstandmeten.nl en RunnerMaps

Beide sites hebben geen openbare API en staan niet toe dat een andere website hun routes ophaalt. De koppeling loopt daarom via wat ze wel aanbieden: routelinks en GPX. Plak een routelink, de app herkent de site en het nummer, en brengt je naar de juiste pagina om de route als GPX te bewaren. Op Android kun je een GPX-bestand of link ook via Delen rechtstreeks naar de geïnstalleerde app sturen.

### Privacy

- Gegevens staan in IndexedDB in de browser. Wis je de browsergegevens, dan zijn ze weg; maak dus af en toe een back-up.
- Een deellink bevat de gegevens zelf, achter de `#`. Dat deel stuurt een browser nooit naar een server. De route gaat alleen mee als je dat aanvinkt, zonder tijden en zonder alles binnen 200 meter van start en finish.
- Het beveiligingsbeleid van de pagina (CSP) staat alleen verkeer met de eigen site toe. De enige uitzondering is de kaartachtergrond van PDOK, en die staat standaard uit.

### Beperking

Een webapp krijgt geen GPS als het scherm uit is. Tijdens een opname blijft het scherm daarom aan. Loop je met een horloge, importeer dan het GPX-bestand.

## Ontwikkelen

Nodig: de .NET SDK uit [global.json](global.json).

```powershell
dotnet watch --project src/RunnersApp.Web
```

```powershell
dotnet test --project tests/RunnersApp.Core.Tests/RunnersApp.Core.Tests.csproj
```

De browsertests draaien op de gepubliceerde site, want offline werken bestaat alleen daar. Met `E2E_BROWSER_CHANNEL` gebruiken ze de browser die je al hebt:

```powershell
./eng/publish.ps1
```

```powershell
$env:E2E_BROWSER_CHANNEL = 'msedge'; dotnet test --project tests/RunnersApp.E2E.Tests/RunnersApp.E2E.Tests.csproj
```

| Map | Inhoud |
|---|---|
| `src/RunnersApp.Core` | Alle rekenregels en bestandsformaten, zonder browser |
| `src/RunnersApp.Web` | Blazor WebAssembly PWA |
| `tests` | Unittests en browsertests (Playwright) |
| `eng` | Publicatie: basispad, beveiligingsbeleid en offline-manifest |

## Onderhoud

- **CI** ([ci.yml](.github/workflows/ci.yml)) bouwt en test elke wijziging en rolt `main` uit naar GitHub Pages. Eenmalig instellen: Settings > Pages > Source: GitHub Actions.
- **Trivy** ([trivy.yml](.github/workflows/trivy.yml)) scant elke wijziging en elke week op kwetsbare pakketten, geheimen en onveilige instellingen. [trivy.yaml](trivy.yaml) bepaalt wanneer dat faalt.
- **Renovate** ([renovate.json](renovate.json)) houdt pakketten, SDK, GitHub Actions en Trivy bij. De [Renovate-app](https://github.com/apps/renovate) moet toegang hebben tot deze repository. Kleine updates voegen zichzelf samen als alles groen is.

Kaartachtergrond: © Kadaster / PDOK, CC BY 4.0.
