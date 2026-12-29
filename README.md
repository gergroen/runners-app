# Runners App

Gratis hardloopapp die ook zonder internet werkt. Je activiteiten, routes en records staan alleen op je eigen apparaat: er is geen account, geen server en geen tracking.

**App:** https://gergroen.github.io/runners-app/

## Wat kan het

- Lopen opnemen met GPS, importeren van je horloge of zelf invoeren
- Een stem die elke kilometer je tijd en tempo noemt, en een klok die vanzelf stilstaat bij een stoplicht
- Intervalschema's maken en lopen, ook met blokgroepen en series, met een fluitje bij elke wissel, ook zonder de loop op te nemen
- Met een groep hetzelfde schema en dezelfde route lopen, met het fluitje bij iedereen tegelijk
- Kaart, tempo per kilometer, grafieken van tempo, hoogte en hartslag, en persoonlijke records (1 km tot en met de marathon)
- Een weekdoel, statistieken per week, maand en jaar, en geschatte tijden op andere afstanden
- Kilometers per paar schoenen
- Activiteiten, records en statistieken delen als link of afbeelding
- Routes tekenen op de kaart, langs paden of in een rechte lijn, met afstand en hoogteprofiel, ook zonder internet in een omgeving die je hebt bewaard
- Een intervalschema op je route zien: waar loop je tempo en waar herstel
- Een rondje laten voorstellen, bijvoorbeeld van 8 kilometer vanaf je huis
- Routes volgen tijdens het lopen, delen en als GPX naar je horloge brengen
- Het weer bij de start: temperatuur, wind en neerslag op de kaart, en de neerslag voor de komende 6 uur
- Een loop plannen op een dag en tijd, met advies over verlichting en kleding, en in je agenda zetten
- Een geplande loop promoten met een afbeelding: tijdstip, startlocatie, route, schema, weer en advies
- Back-up maken en terugzetten, ook om naar een ander apparaat te gaan

### Opnemen

Tijdens het lopen is het scherm er alleen voor de loop: grote cijfers, je tempo van dit moment en een kaart. De tabbladen zijn dan weg, en pauzeren doe je door de knop ingedrukt te houden, zodat een mouw of een regendruppel de loop niet stilzet. De loop vult het hele scherm en de terugknop doet niets, tot je pauzeert.

- **Broekzak**: maakt het scherm zwart en doof voor aanraken, zodat je telefoon met het scherm aan in je zak kan. GPS, fluitje en stem gaan door. Anderhalve seconde drukken op Openen brengt de cijfers terug.
- **Afstand**: de app telt pas verder als je echt van je plek bent ([RunRecorder.cs](src/RunnersApp.Core/Tracks/RunRecorder.cs)). In een nagerekende loop met gewone GPS-ruis kwam de afstand 1 tot 4 procent te hoog uit, het meest tussen hoge gebouwen.
- **Automatische pauze**: sta je stil, dan staat de klok stil. Tijdens een intervalschema niet, want dat loopt op de klok. Uitzetten kan onder Hulp onderweg.
- **Stem**: noemt elke kilometer je tijd. De app gebruikt alleen een Nederlandse stem die op de telefoon zelf staat; andere stemmen sturen de tekst naar een dienst op internet. Heeft je telefoon er geen, dan zie je de keuze niet.

Na afloop zie je per blok van je schema hoe het ging, en grafieken van je tempo, de hoogte en je hartslag.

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

Een schema bestaat uit een warming-up, een aantal herhalingen van blokken en een cooling-down. Een blok duurt een vaste tijd of een vaste afstand en kan een doeltempo hebben.

Blokken kun je verdelen over blokgroepen, elk met een eigen aantal herhalingen, en alle groepen samen herhaal je als serie. Zo maak je 3 × (4 × 400 m met 1:00 herstel, dan 3:00 herstel): groep 1 is 4 × de 400 meter met herstel, groep 2 is een blok herstel van 3:00, en het aantal series is 3.

Begin met een voorbeeld of maak er zelf een: je schema's staan onder het tabblad Routes, bij Intervalschema's. Tik op een schema om het aan te passen, te lopen of te plannen, of kies het bij Opnemen. Tijdens het lopen zie je wat er nog over is van het blok, je tempo in dat blok en wat er daarna komt.

Kies je er een route bij, dan kleurt de kaart waar elk blok valt ([IntervalLayout.cs](src/RunnersApp.Core/Intervals/IntervalLayout.cs)). Dat kan vooraf op de pagina van de route, en onderweg schuift het met je mee. Blokken op afstand liggen vast. Blokken op tijd zijn een schatting met het doeltempo, of anders met de tempo's voor rustig en tempo uit Instellingen. Standaard volgen die je laatste loopjes (zonder loopjes 6:30 en 5:31 per kilometer). Loop je twee keer over dezelfde plek, dan ligt het eerste blok boven; klap de regel onder de kaart open voor een lijst met alle blokken.

Je kunt een schema ook lopen zonder op te nemen, bijvoorbeeld op de loopband of de baan: zet "Loop ook opnemen" uit. De app gebruikt dan geen GPS en bewaart niets. Een blok op afstand sluit je dan zelf af met Volgend blok.

Zonder opname kan een schema met alleen blokken op tijd ook met het scherm op slot. De app maakt dan van het hele schema een doorlopend geluid ([WhistleTrack.cs](src/RunnersApp.Core/Intervals/WhistleTrack.cs)), want geluid dat al speelt gaat door als de klokken van een webapp stilstaan. De telefoon ziet dat als muziek: een andere muziekapp stopt waarschijnlijk, en pauzeren kan op het vergrendelscherm.

Aan het fluitje hoor je wat er komt: een keer lang is tempo, twee keer kort is rustig aan en drie keer is klaar. Het geluid wordt in C# uitgerekend ([Whistle.cs](src/RunnersApp.Core/Intervals/Whistle.cs)), er is geen geluidsbestand. Zet op een iPhone de stille modus uit, anders hoor je het mogelijk niet.

### Samen lopen

Start een schema en tik onder Samen lopen met een groep op Groep uitnodigen. De app maakt een link met het schema, de route die je volgt en het moment waarop je begon. Wie hem opent en op Meedoen tikt, haakt in bij het blok waar de groep dan is. Er komt geen server aan te pas: elke telefoon rekent uit de starttijd zelf uit wanneer het fluitje klinkt ([GroupRun.cs](src/RunnersApp.Core/Sharing/GroupRun.cs)). Internet is alleen nodig om de link te versturen en te openen.

Daarom gelden er een paar regels. Een schema met blokken op afstand kan niet, want die duren voor iedereen anders lang. En in een groep kun je niet pauzeren of een blok overslaan; stoppen kan wel. Valt de app weg, dan haak je met Verder weer in waar de groep dan is.

Telefoons lopen niet allemaal precies gelijk. De app vergelijkt de klok daarom met die van de site ([ClockComparison.cs](src/RunnersApp.Core/Sharing/ClockComparison.cs)) en rekent het verschil weg. In tests in een browser op een computer lagen de fluitjes daarna meestal binnen 0,1 seconde van elkaar, en met een trage verbinding ongeveer een kwart seconde.

Op een iPhone opent een link in Safari en niet in de app op het beginscherm. Plak hem dan in de app, bij Opnemen onder Samen lopen. Een groepsloop zonder opname kan ook met het scherm op slot. De route gaat alleen mee als de starter de loop opneemt.

### Routes

Tik op de kaart waar je langs wilt; de app zoekt een weg over paden en straten en telt de afstand. Voetpaden gaan voor, dan fietspaden en onverharde paden, dan straten en pas als laatste doorgaande wegen. Een klein stukje om mag daarvoor, een grote omweg niet. Punten kun je verslepen, verwijderen of ertussen zetten, en een stuk kan ook een rechte lijn zijn. Verder: ongedaan maken, terug naar start, dezelfde weg terug, omdraaien, plaats zoeken, luchtfoto, hoogteprofiel en beginnen met een GPX-bestand.

Weet je geen route, zet dan alleen het startpunt neer en laat een rondje maken ([LoopRoute.cs](src/RunnersApp.Core/Routes/LoopRoute.cs)). De app past de grootte aan tot de lengte klopt, haalt doodlopende stukjes eruit en probeert een andere richting als het niet lukt. Meestal scheelt het minder dan 10 procent; in een dorp met weinig wegen lukt het soms niet.

Een bewaarde route kun je delen als link, downloaden als GPX voor je horloge, en volgen bij Opnemen: je ziet dan waar je bent, hoe ver het nog is en of je van de route af bent. Dat werkt ook zonder internet; de kaartachtergrond is er dan alleen in een bewaarde omgeving.

Bij Route tekenen bewaar je een omgeving van 10 bij 10 kilometer op je apparaat: de paden en de kaart, samen ongeveer 5 tot 25 MB. Daar teken je daarna ook zonder internet. Plaatsen zoeken, nieuwe hoogteprofielen en de luchtfoto hebben wel internet nodig. Bijwerken en verwijderen kan daar ook, of bij Instellingen. Een omgeving zit niet in de back-up.

Alles komt uit open gegevens van PDOK: de paden uit TOP10NL, de hoogtes uit het AHN en de plaatsen uit de Locatieserver. Daarom werkt tekenen alleen in Nederland. De weg langs de paden ([PathNetwork.cs](src/RunnersApp.Core/Routes/PathNetwork.cs)), kaart ([MapWindow.cs](src/RunnersApp.Core/Tracks/MapWindow.cs)) en hoogtes ([ElevationGrid.cs](src/RunnersApp.Core/Routes/ElevationGrid.cs)) rekent de app zelf uit in C#. Een stoep staat niet apart in de gegevens, dus in een woonwijk loopt een route vaak gewoon over de straat. De app weet ook niet of een pad is afgesloten of privé is.

### Weer

Zet je het weer aan, dan staat op de kaart van je route wat je bij de start kunt verwachten: de temperatuur, de windrichting met windkracht (Beaufort) en wat er het komende uur valt, regen in mm en sneeuw in cm. De pijl wijst waar de wind heen waait, de letters zeggen waar hij vandaan komt. Daaronder, en bij Opnemen, staat hoeveel neerslag er de komende 6 uur valt; klap dat open voor een grafiek per uur. Zonder route vraagt de app je locatie, maar pas als je Neerslag openklapt.

De verwachting komt van [Open-Meteo](https://open-meteo.com/) (CC BY 4.0), dat voor Nederland het model van het KNMI gebruikt. Dat geeft de neerslag per uur, dus fijner is de grafiek niet. De neerslag voor het komende uur op de kaart rekent de app uit de twee uren waar dat in valt ([WeatherForecast.cs](src/RunnersApp.Core/Weather/WeatherForecast.cs)). Het is geen buienradar: een korte bui kan eerder of later vallen. Zonder internet blijft een opgehaalde verwachting nog ongeveer 3 uur bruikbaar, zolang de app open blijft. Open-Meteo is gratis voor niet-commercieel gebruik.

### Loop plannen

Plan een loop vanaf het overzicht, een route of een schema: kies een dag en tijd en, als je wilt, een route, een intervalschema en een startlocatie. De app schat hoe lang je bezig bent met het schema en de lengte van de route. Zonder allebei rekent hij met een uur. Een melding op het moment zelf kan de app niet geven; zet de loop daarvoor in je agenda, die herinnert je een uur van tevoren. Verandert de loop daarna, zet hem dan opnieuw in je agenda.

Neem je de loop op rond het geplande moment, of importeer je hem daarna, dan vinkt de app hem af.

- **Verlichting**: de app rekent zelf uit waar de zon staat ([Sun.cs](src/RunnersApp.Core/Planning/Sun.cs)) en kijkt of het tijdens je loop schemerig of donker is. Dat werkt ook zonder internet. Waar lantaarns staan weet hij niet.
- **Weer**: de verwachting voor de uren dat je loopt, tot ongeveer 13 dagen vooruit. Meer dan 5 dagen vooruit is die nog onzeker.
- **Kleding**: een advies naar hoe koud het aanvoelt, met regen, wind en zon erbij ([ClothingAdvice.cs](src/RunnersApp.Core/Planning/ClothingAdvice.cs)). De grenzen zijn vuistregels van hardloopmerken en winkels, geen wetenschap. Zonder weer is er geen kledingadvies.

Klap Loop promoten open voor een afbeelding met alles wat bekend is, om te delen in een groepsapp of op sociale media. Er hoort een link bij waarmee een ander de route kan bekijken en bewaren. De kaart staat er alleen op als je die hebt aangezet. Het weer op een gedeelde afbeelding verandert niet mee.

### Privacy

- Gegevens staan in IndexedDB in de browser, bewaarde omgevingen in Cache Storage. Wis je de browsergegevens, dan zijn ze weg. Safari doet dat ook uit zichzelf bij een site die je een week niet gebruikt, behalve als de app op je beginscherm staat. De app vraagt daarom na een paar nieuwe loopjes om een back-up.
- Een deellink bevat de gegevens zelf, achter de `#`. Dat deel stuurt een browser nooit naar een server. De route gaat alleen mee als je dat aanvinkt, zonder tijden en zonder alles binnen 200 meter van start en finish. Een getekende route deel je wel helemaal, want de ontvanger wil hem kunnen lopen. Dat geldt ook voor de link van een groepsloop; daar staat ook in hoe laat je begon. Deel je een geplande loop, dan weet iedereen die de afbeelding of de link ziet waar en wanneer je loopt.
- Het beveiligingsbeleid van de pagina (CSP) staat alleen verkeer toe met de eigen site, met PDOK (de open kaartdienst van de overheid) en met de weerdienst Open-Meteo. De kaart en het weer staan standaard uit. Zet je de kaart aan, dan kan PDOK zien welk gebied je bekijkt en welke plaats je zoekt, maar je loops gaan er niet heen. Zet je het weer aan, dan ziet Open-Meteo je internetadres en waar je start, afgerond op ongeveer een kilometer. Voor een geplande loop vraagt de app altijd de hele twee weken op, zodat Open-Meteo niet weet wanneer je loopt. Die dienst kan dat volgens zijn voorwaarden tot 90 dagen in logbestanden bewaren.

### Beperking

Een webapp krijgt geen GPS als het scherm uit is. Tijdens een opname blijft het scherm daarom aan; lukt dat niet, dan zegt de app het. Dat geldt ook voor het fluitje van een intervalschema, behalve met de keuze "Ook met scherm op slot". Gebruik daarom Broekzak en niet de aan/uit-knop als je telefoon je zak in gaat. Valt de GPS toch weg, dan zegt de app hoe lang; over dat stuk loopt een rechte lijn. Loop je met een horloge, importeer de loop dan achteraf.

De thuisknop en het overzicht van open apps kan een webapp niet uitzetten. In het hele scherm zijn ze wel verborgen, en op Android kun je de app [vastzetten](https://support.google.com/android/answer/9455138?hl=nl). Een browser vult het scherm alleen vanuit een tik: de eerste keer terug sluit het hele scherm, en de volgende tik op het scherm vult het weer. Niet elke browser kan het hele scherm vullen.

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

Met `E2E_BROWSER` op `webkit` draaien ze in de motor van Safari. De WebKit van Playwright mist op sommige systemen geluid of een datumveld; de tests die dat nodig hebben, slaan dan zichzelf over.

| Map | Inhoud |
|---|---|
| `src/RunnersApp.Core` | Alle rekenregels en bestandsformaten, zonder browser |
| `src/RunnersApp.Web` | Blazor WebAssembly PWA |
| `tests` | Unittests en browsertests (Playwright) |
| `eng` | Publicatie: basispad, beveiligingsbeleid en offline-manifest |

## Onderhoud

- **CI** ([ci.yml](.github/workflows/ci.yml)) bouwt elke wijziging, test die in Chromium en WebKit en rolt `main` uit naar GitHub Pages. Eenmalig instellen: Settings > Pages > Source: GitHub Actions.
- **Trivy** ([trivy.yml](.github/workflows/trivy.yml)) scant elke wijziging en elke week op kwetsbare pakketten, geheimen en onveilige instellingen. [trivy.yaml](trivy.yaml) bepaalt wanneer dat faalt.
- **Renovate** ([renovate.json](renovate.json)) houdt pakketten, SDK, GitHub Actions en Trivy bij. De [Renovate-app](https://github.com/apps/renovate) moet toegang hebben tot deze repository. Kleine updates voegen zichzelf samen als alles groen is.

Kaart, luchtfoto en paden: © Kadaster / PDOK, CC BY 4.0.
