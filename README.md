# Runners App

Gratis hardloopapp die ook zonder internet werkt. Je activiteiten, routes en records staan alleen op je eigen apparaat: er is geen account, geen server en geen tracking.

**App:** https://gergroen.github.io/runners-app/

## Wat kan het

- Lopen opnemen met GPS, importeren van je horloge of zelf invoeren
- Intervalschema's maken en lopen, met een fluitje bij elke wissel, ook zonder de loop op te nemen
- Kaart, tempo per kilometer, hoogtemeters, hartslag en persoonlijke records (1 km tot en met de marathon)
- Statistieken per week, maand en jaar
- Activiteiten, records en statistieken delen als link of afbeelding
- Routes tekenen op de kaart, langs paden of in een rechte lijn, met afstand en hoogteprofiel
- Routes volgen tijdens het lopen, delen en als GPX naar je horloge brengen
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

### Routes

Tik op de kaart waar je langs wilt; de app zoekt de kortste weg over straten en paden en telt de afstand. Punten kun je verslepen, verwijderen of ertussen zetten, en een stuk kan ook een rechte lijn zijn. Verder: ongedaan maken, terug naar start, dezelfde weg terug, omdraaien, plaats zoeken, luchtfoto, hoogteprofiel en beginnen met een GPX-bestand.

Een bewaarde route kun je delen als link, downloaden als GPX voor je horloge, en volgen bij Opnemen: je ziet dan waar je bent, hoe ver het nog is en of je van de route af bent. Dat laatste werkt ook zonder internet, dan zonder kaartachtergrond.

Alles komt uit open gegevens van PDOK: de paden uit TOP10NL, de hoogtes uit het AHN en de plaatsen uit de Locatieserver. Daarom werkt tekenen alleen in Nederland en met internet. Kortste weg ([PathNetwork.cs](src/RunnersApp.Core/Routes/PathNetwork.cs)), kaart ([MapWindow.cs](src/RunnersApp.Core/Tracks/MapWindow.cs)) en hoogtes ([ElevationGrid.cs](src/RunnersApp.Core/Routes/ElevationGrid.cs)) rekent de app zelf uit in C#. De app loopt liever niet langs een drukke weg, maar weet niet of een pad is afgesloten of privé is.

### Privacy

- Gegevens staan in IndexedDB in de browser. Wis je de browsergegevens, dan zijn ze weg; maak dus af en toe een back-up.
- Een deellink bevat de gegevens zelf, achter de `#`. Dat deel stuurt een browser nooit naar een server. De route gaat alleen mee als je dat aanvinkt, zonder tijden en zonder alles binnen 200 meter van start en finish. Een getekende route deel je wel helemaal, want de ontvanger wil hem kunnen lopen.
- Het beveiligingsbeleid van de pagina (CSP) staat alleen verkeer toe met de eigen site en met PDOK, de open kaartdienst van de overheid. De kaart staat standaard uit. Zet je hem aan, dan kan PDOK zien welk gebied je bekijkt en welke plaats je zoekt, maar je loops gaan er niet heen.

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

Kaart, luchtfoto en paden: © Kadaster / PDOK, CC BY 4.0.
