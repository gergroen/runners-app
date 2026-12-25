# Runners App

Gratis hardloopapp die ook zonder internet werkt. Je activiteiten, routes en records staan alleen op je eigen apparaat: er is geen account, geen server en geen tracking.

**App:** https://gergroen.github.io/runners-app/

## Wat kan het

- Lopen opnemen met GPS, importeren van je horloge of zelf invoeren
- Intervalschema's maken en lopen, met een fluitje bij elke wissel, ook zonder de loop op te nemen
- Kaart, tempo per kilometer, hoogtemeters, hartslag en persoonlijke records (1 km tot en met de marathon)
- Statistieken per week, maand en jaar
- Activiteiten, records en statistieken delen als link of afbeelding
- Routes van afstandmeten.nl en RunnerMaps bewaren voor onderweg, en eigen GPX daarheen brengen
- Back-up maken en terugzetten, ook om naar een ander apparaat te gaan

### Sporthorloges

Importeren leest FIT, TCX en GPX, los of in een zip-bestand. De app laat per merk zien hoe je aan het bestand komt.

| Horloge | Zo komt een loop in de app |
|---|---|
| Garmin | Origineel bestand exporteren uit Garmin Connect, of met USB rechtstreeks uit de map GARMIN/Activity |
| Samsung Galaxy Watch | Loop in Samsung Health exporteren als GPX en delen met de app |
| Apple Watch | "Exporteer alle gezondheidsgegevens" in de app Gezondheid; de app haalt de loops en routes eruit |
| Polar, Suunto, Coros, Fitbit en andere | FIT, TCX of GPX exporteren; het zip-bestand van een Strava-export werkt ook |

Vanzelf synchroniseren kan niet. Samsung en Apple geven alleen apps op de telefoon zelf toegang. Garmin heeft wel een persoonlijke API, maar die weigert aanvragen vanuit een browser, en een eigen server past niet bij deze app. Loops die er al staan, herkent de app. Je kunt dus steeds opnieuw alles exporteren.

Afstand en tijd berekent de app uit het GPS-spoor, zodat ze kloppen met de kaart en de kilometertijden. Ze kunnen daardoor iets afwijken van je horloge.

### Intervalschema's

Een schema bestaat uit een warming-up, een aantal herhalingen van blokken en een cooling-down. Een blok duurt een vaste tijd of een vaste afstand en kan een doeltempo hebben. Kies het schema bij Opnemen; tijdens het lopen zie je wat er nog over is van het blok, je tempo in dat blok en wat er daarna komt.

Je kunt een schema ook lopen zonder op te nemen, bijvoorbeeld op de loopband of de baan: zet "Loop ook opnemen" uit. De app gebruikt dan geen GPS en bewaart niets. Een blok op afstand sluit je dan zelf af met Volgend blok.

Zonder opname kan een schema met alleen blokken op tijd ook met het scherm op slot. De app maakt dan van het hele schema een doorlopend geluid ([WhistleTrack.cs](src/RunnersApp.Core/Intervals/WhistleTrack.cs)), want geluid dat al speelt gaat door als de klokken van een webapp stilstaan. De telefoon ziet dat als muziek: een andere muziekapp stopt waarschijnlijk, en pauzeren kan op het vergrendelscherm.

Aan het fluitje hoor je wat er komt: een keer lang is tempo, twee keer kort is rustig aan en drie keer is klaar. Het geluid wordt in C# uitgerekend ([Whistle.cs](src/RunnersApp.Core/Intervals/Whistle.cs)), er is geen geluidsbestand. Zet op een iPhone de stille modus uit, anders hoor je het mogelijk niet.

### Koppeling met afstandmeten.nl en RunnerMaps

Beide sites hebben geen openbare API en staan niet toe dat een andere website hun routes ophaalt. De koppeling loopt daarom via wat ze wel aanbieden: routelinks en GPX. Plak een routelink, de app herkent de site en het nummer, en brengt je naar de juiste pagina om de route als GPX te bewaren. Op Android kun je een bestand of link ook via Delen rechtstreeks naar de geïnstalleerde app sturen.

### Privacy

- Gegevens staan in IndexedDB in de browser. Wis je de browsergegevens, dan zijn ze weg; maak dus af en toe een back-up.
- Een deellink bevat de gegevens zelf, achter de `#`. Dat deel stuurt een browser nooit naar een server. De route gaat alleen mee als je dat aanvinkt, zonder tijden en zonder alles binnen 200 meter van start en finish.
- Het beveiligingsbeleid van de pagina (CSP) staat alleen verkeer met de eigen site toe. De enige uitzondering is de kaartachtergrond van PDOK, en die staat standaard uit.

### Beperking

Een webapp krijgt geen GPS als het scherm uit is. Tijdens een opname blijft het scherm daarom aan. Dat geldt ook voor het fluitje van een intervalschema, behalve met de keuze "Ook met scherm op slot". Loop je met een horloge, importeer de loop dan achteraf.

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
