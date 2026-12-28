using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RunnersApp.Core.Formatting;
using RunnersApp.Core.Tests;
using RunnersApp.Core.Tracks;
using RunnersApp.Core.Weather;
using static Microsoft.Playwright.Assertions;

namespace RunnersApp.E2E.Tests;

/// <summary>Routes tekenen en volgen, op het verzonnen stratenplan van <see cref="PdokFiles"/>.</summary>
public sealed partial class AppTests
{
    /// <summary>De plaats die de zoekfunctie vindt; ligt op een kruising.</summary>
    private static readonly TrackPoint Found = Crossing(4, 4);

    private bool _mapAllowed;
    private bool _wasOffline;
    private bool _weatherAllowed;

    /// <summary>Na zoveel antwoorden valt de verbinding weg.</summary>
    private int _mapAnswers = int.MaxValue;

    /// <summary>Wat er in beeld hoort te zijn. Zo klopt een tik alleen als de app hetzelfde uitrekent.</summary>
    private MapWindow _window = null!;

    /// <summary>De verbinding is weg. Meldingen daarover kunnen nog komen als hij alweer terug is.</summary>
    private bool MapOffline
    {
        get;
        set
        {
            field = value;
            _wasOffline |= value;
        }
    }

    private ILocator Map => _page.GetByRole(AriaRole.Application);

    private ILocator Stops => _page.Locator("[data-stop]");

    [Fact]
    public async Task Route_is_drawn_along_the_streets_and_can_be_changed_later()
    {
        await FakeMapAsync();
        await OpenAsync("routes");
        await ClickLinkAsync("Route tekenen");
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "Kaart aanzetten" })).ToBeVisibleAsync();
        Assert.Empty(_foreignRequests);
        await OpenMapAsync();

        await TapAsync(3, 2);
        await TapAsync(5, 5);
        await ExpectDrawnAsync(Streets(rows: 2, columns: 3));

        await _page.GetByRole(AriaRole.Group, new() { Name = "Lijn naar het volgende punt" }).GetByText("Rechte lijn").ClickAsync();
        await TapAsync(3, 3);
        await ExpectDrawnAsync(Streets(rows: 2, columns: 3) + Geo.Distance(Crossing(5, 5), Crossing(3, 3)));
        await ClickAsync("Ongedaan maken");
        await ExpectDrawnAsync(Streets(rows: 2, columns: 3));

        await DragStopAsync(1, 3, 5);
        await ExpectDrawnAsync(Streets(rows: 0, columns: 3));
        await _page.GetByLabel("Naam").FillAsync("Proefrondje");
        await ClickAsync("Bewaren");
        await Expect(Heading("Proefrondje")).ToBeVisibleAsync();
        await ReloadAsync();
        await Expect(_page.GetByRole(AriaRole.Img, new() { Name = "Kaart van Proefrondje" })).ToBeVisibleAsync();

        await ClickLinkAsync("Aanpassen");
        await ExpectDrawnAsync(Streets(rows: 0, columns: 3));
        await Expect(Stops).ToHaveCountAsync(2);
        await ClickAsync("Zelfde weg terug");
        await ExpectDrawnAsync(Streets(rows: 0, columns: 6));

        // Weggaan zonder te bewaren vraagt eerst of dat de bedoeling is.
        var questions = new List<string>();
        _page.Dialog += (_, dialog) =>
        {
            questions.Add(dialog.Message);
            _ = questions.Count == 1 ? dialog.DismissAsync() : dialog.AcceptAsync();
        };
        await ClickLinkAsync("Statistieken");
        await Expect(Heading("Route aanpassen")).ToBeVisibleAsync();
        await ExpectDrawnAsync(Streets(rows: 0, columns: 6));
        await ClickLinkAsync("Routes");
        await Expect(Heading("Routes")).ToBeVisibleAsync();
        Assert.Equal(["Je route is nog niet bewaard. Toch weggaan?", "Je route is nog niet bewaard. Toch weggaan?"], questions);

        await _page.GetByRole(AriaRole.Link, new() { Name = "Proefrondje" }).ClickAsync();
        await Expect(_page.GetByText(DistanceText(Streets(rows: 0, columns: 3))).First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Selected_point_can_be_changed_and_removed()
    {
        await FakeMapAsync();
        await OpenAsync("routes/nieuw");
        await OpenMapAsync();
        await TapAsync(3, 2);
        await TapAsync(3, 5);
        await TapAsync(5, 5);
        await ExpectDrawnAsync(Streets(rows: 2, columns: 3));

        await ClickStopAsync(1);
        await Expect(_page.GetByRole(AriaRole.Group, new() { Name = "Punt 2" })).ToBeVisibleAsync();
        await ClickAsync("Punt verwijderen");
        await Expect(Stops).ToHaveCountAsync(2);
        await ExpectDrawnAsync(Streets(rows: 2, columns: 3));

        await ClickStopAsync(1);
        await _page.GetByRole(AriaRole.Group, new() { Name = "Lijn naar dit punt" }).GetByText("Rechte lijn").ClickAsync();
        await ExpectDrawnAsync(Geo.Distance(Crossing(3, 2), Crossing(5, 5)));
        await ClickAsync("Punt ertussen");
        await Expect(Stops).ToHaveCountAsync(3);
        await ExpectDrawnAsync(Geo.Distance(Crossing(3, 2), Crossing(5, 5)));

        await ClickAsync("Wissen");
        await Expect(Stops).ToHaveCountAsync(0);
        await ClickAsync("Bewaren");
        await Expect(_page.GetByText("Zet eerst minstens twee punten op de kaart.")).ToBeVisibleAsync();
        await ClickAsync("Ongedaan maken");
        await Expect(Stops).ToHaveCountAsync(3);
    }

    [Fact]
    public async Task Map_moves_and_zooms_with_mouse_fingers_and_keyboard()
    {
        await FakeMapAsync();
        await OpenAsync("routes/nieuw");
        await OpenMapAsync();
        await TapAsync(4, 3);

        var (x, y) = await PlaceAsync(4, 4);
        await _page.Mouse.MoveAsync(x, y);
        await _page.Mouse.DownAsync();
        await _page.Mouse.MoveAsync(x - 20, y + 10);
        await _page.Mouse.MoveAsync(x - 50, y + 30);
        await _page.Mouse.UpAsync();
        _window = _window.Transform(1, -50, 30);
        await TapAsync(4, 5);
        await ExpectDrawnAsync(Streets(rows: 0, columns: 2));

        // Twee vingers uit elkaar: van 100 naar 160 beeldpunten. Alleen Chromium kan dat nadoen.
        var box = await ScrollToMapAsync();
        if (site.IsChromium)
        {
            var (middleX, middleY) = (box.X + 180, box.Y + 250);
            await using var touch = await _context.NewCDPSessionAsync(_page);
            await FingersAsync(touch, "touchStart", middleX, middleY, 50);
            await FingersAsync(touch, "touchMove", middleX, middleY, 65);
            await FingersAsync(touch, "touchMove", middleX, middleY, 80);
            await touch.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchEnd", ["touchPoints"] = Array.Empty<object>() });
            _window = _window.ZoomTo(_window.Zoom + Math.Log2(1.6), 180, 250);
        }

        await TapAsync(5, 5);
        await ExpectDrawnAsync(Streets(rows: 1, columns: 2));
        await Expect(Stops).ToHaveCountAsync(3);

        (x, y) = await PlaceAsync(4, 5);
        await _page.Mouse.MoveAsync(x, y);
        await _page.Mouse.WheelAsync(0, 150);
        _window = _window.ZoomTo(_window.Zoom - 0.5, x - box.X, y - box.Y);
        await TapAsync(5, 4);
        await ExpectDrawnAsync(Streets(rows: 1, columns: 3));

        // Zonder muis: met de pijltjes schuiven en met Enter een punt in het midden zetten.
        await Map.FocusAsync();
        await _page.Keyboard.PressAsync("ArrowUp");
        await _page.Keyboard.PressAsync("Enter");
        await Expect(Stops).ToHaveCountAsync(5);

        await _page.GetByRole(AriaRole.Button, new() { Name = "Mijn locatie" }).ClickAsync();
        await Expect(_page.Locator(".livemap .me")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Luchtfoto aan" }).ClickAsync();
        await Expect(_page.Locator(".livemap image[href*=luchtfoto]").First).ToBeAttachedAsync();
    }

    [Fact]
    public async Task Gpx_route_gets_heights_and_travels_by_file_and_link()
    {
        await FakeMapAsync();
        await OpenAsync("routes/nieuw");
        await OpenMapAsync();
        await _page.GetByLabel("Of begin met een GPX-bestand").SetInputFilesAsync(GpxFile("Rondje plas", 5_310, withTime: false));
        await Expect(_page.GetByLabel("Naam")).ToHaveValueAsync("Rondje plas");
        await ExpectDrawnAsync(5_310);

        // De hoogtes uit het bestand gelden tot de lijn verandert; daarna komen ze van de kaart.
        var heights = _page.GetByRole(AriaRole.Group, new() { Name = "Hoogteprofiel" });
        await UnfoldAsync("Hoogte");
        await Expect(heights).ToBeVisibleAsync();
        await ClickAsync("Omdraaien");
        await Expect(heights).Not.ToBeVisibleAsync();
        await ClickAsync("Bewaren");
        await Expect(Heading("Rondje plas")).ToBeVisibleAsync();
        await UnfoldAsync("Hoogte");
        await heights.Locator(".slot").Nth(40).HoverAsync();
        await Expect(heights.Locator(".tip")).ToHaveTextAsync(new Regex(@"^\s*2,6 km: \d+ m\s*$"));
        await ReloadAsync();
        await UnfoldAsync("Hoogte");
        await Expect(heights).ToBeVisibleAsync();

        await UnfoldAsync("Naar je horloge");
        var download = await _page.RunAndWaitForDownloadAsync(() => ClickAsync("GPX downloaden"));
        var gpx = Gpx.Read(await File.ReadAllTextAsync((await download.PathAsync())!, TestContext.Current.CancellationToken));
        Assert.Equal(5_310, gpx.Track.DistanceMeters, 15.0);
        Assert.True(gpx.Track.HasElevation);

        await UnfoldAsync("Delen");
        await ClickAsync("Link kopiëren");
        await Expect(_page.GetByText("Tekst en link gekopieerd.")).ToBeVisibleAsync();
        var link = Regex.Match(await CopiedAsync(), @"http\S+").Value;
        await using var other = await site.Browser.NewContextAsync();
        var page = await other.NewPageAsync();
        await page.GotoAsync(link);
        await page.GetByRole(AriaRole.Button, new() { Name = "Bewaren in mijn routes" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Img, new() { Name = "Kaart van Rondje plas" })).ToBeVisibleAsync();
        await Expect(page.GetByText(DistanceText(5_310, margin: 30)).First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Route_is_followed_during_a_run_and_after_a_crash()
    {
        await FakeMapAsync();
        await OpenAsync("routes/nieuw");
        await OpenMapAsync();
        await TapAsync(3, 3);
        await TapAsync(5, 3);
        await ExpectDrawnAsync(Streets(rows: 2, columns: 0));
        await _page.GetByLabel("Naam").FillAsync("Rechtdoor");
        await ClickAsync("Bewaren");
        await ClickLinkAsync("Route lopen");

        var left = _page.Locator(".livemap .status");
        await Expect(left).ToHaveTextAsync(LeftText("Rechtdoor", Streets(rows: 2, columns: 0)));
        await MoveToAsync(3, 3);
        await ClickAsync("Start");
        await Expect(_page.Locator(".livemap .me")).ToBeVisibleAsync();
        await MoveToAsync(4, 3);
        await Expect(left).ToHaveTextAsync(LeftText("Rechtdoor", Streets(rows: 1, columns: 0)));

        var warning = _page.GetByText("Je bent van de route af.");
        await Expect(warning).Not.ToBeVisibleAsync();
        await MoveToAsync(4.2, 3.8);
        await Expect(warning).ToBeVisibleAsync();
        await MoveToAsync(4.5, 3);
        await Expect(warning).Not.ToBeVisibleAsync();
        await HoldPauseAsync();
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Verder" })).ToBeVisibleAsync();

        // Onderweg is er niet altijd internet; dan is er geen kaartachtergrond, maar de route werkt gewoon.
        await LoseConnectionAsync();
        await ReloadAsync();

        await Expect(_page.GetByText("Je vorige opname was niet afgerond.")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Application, new() { Name = "Kaart van Rechtdoor" })).ToBeVisibleAsync();
        await ClickAsync("Verder");
        await MoveToAsync(5, 3);
        await Expect(left).ToHaveTextAsync("Rechtdoor: nog 0,00 km");
        await HoldPauseAsync();
        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await ClickAsync("Weggooien");
        await Expect(_page.GetByRole(AriaRole.Combobox, new() { Name = "Route volgen" })).ToBeVisibleAsync();
        await _context.SetOfflineAsync(false);
    }

    [Fact]
    public async Task Drawing_without_connection_says_so_and_can_be_repaired()
    {
        await FakeMapAsync();
        await OpenAsync("routes/nieuw");
        await OpenMapAsync();
        MapOffline = true;
        await TapAsync(3, 2);
        await TapAsync(5, 5);

        await Expect(_page.GetByText("De paden zijn nu niet op te halen.")).ToBeVisibleAsync();
        await ExpectDrawnAsync(Geo.Distance(Crossing(3, 2), Crossing(5, 5)));

        MapOffline = false;
        await ClickAsync("Opnieuw proberen");
        await ExpectDrawnAsync(Streets(rows: 2, columns: 3));
        await Expect(_page.GetByText("De paden zijn nu niet op te halen.")).Not.ToBeVisibleAsync();
    }

    [Fact]
    public async Task Saved_area_can_be_drawn_on_without_connection()
    {
        Assert.SkipUnless(site.IsChromium, "Een tijdelijk venster van WebKit vergeet de bewaarde kaart bij het herladen; Safari zelf niet.");
        await FakeMapAsync();
        await OpenAsync("routes/nieuw");
        await OpenMapAsync();
        _mapAnswers = 100;
        await UnfoldAsync("Offline tekenen");
        await ClickAsync("Deze omgeving bewaren");
        var saved = _page.GetByRole(AriaRole.List, new() { Name = "Bewaarde omgevingen" });
        await Expect(saved.GetByText("Nog niet compleet")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        await Expect(_page.GetByText("Kijk of je internet hebt")).ToBeVisibleAsync();

        // Verder waar het ophield, zonder alles opnieuw op te halen.
        (_mapAnswers, MapOffline) = (int.MaxValue, false);
        var before = _foreignRequests.Count;
        await ClickAsync("Verder");
        await Expect(saved.GetByText("Omgeving Proefstraat")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        await Expect(saved.GetByText("Bewaard op")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        var stored = await _page.EvaluateAsync<int>("caches.open('offline-map').then(cache => cache.keys()).then(keys => keys.length)");
        Assert.InRange(_foreignRequests.Count - before, 1, stored - 50);

        await LoseConnectionAsync();
        await ReloadAsync();
        await UnfoldAsync("1 omgeving bewaard");
        await ClickAsync("Tonen");
        await Expect(_page.Locator(".livemap .area")).ToHaveCountAsync(1);

        // De omgeving past niet precies in beeld. Wat er buiten valt blijft leeg.
        await _page.WaitForFunctionAsync("""
            async () => {
                const images = [...document.querySelectorAll('.livemap image')];
                const saved = await Promise.all(images.map(image => caches.match(image.href.baseVal, { cacheName: 'offline-map' })));
                return images.length > 0 && saved.every(Boolean);
            }
            """);
        await ZoomInAsync(15);
        await TapAsync(4, 3);
        await TapAsync(5, 5);
        await ExpectDrawnAsync(Streets(rows: 1, columns: 2));
        await Expect(_page.GetByText("De paden zijn nu niet op te halen.")).Not.ToBeVisibleAsync();

        // Verder ingezoomd zijn er geen tegels bewaard; dan komen de bewaarde vergroot in beeld.
        await ZoomInAsync(17);
        await Expect(_page.Locator(".livemap image[href*='EPSG:3857/17/']")).ToHaveCountAsync(0);
        var tile = await _page.Locator(".livemap image[href*='EPSG:3857/15/']").First.GetAttributeAsync("href");
        Assert.True(await _page.EvaluateAsync<bool>("async url => { const image = new Image(); image.src = url; await image.decode(); return image.naturalWidth > 0; }", tile));

        // Een omgeving uit de tijd van de grijze kaart blijft zonder internet zichtbaar, en gaat bij verwijderen ook echt weg.
        Assert.Contains("/standaard/", tile, StringComparison.Ordinal);
        Assert.True(await _page.EvaluateAsync<bool>("""
            async url => {
                const cache = await caches.open('offline-map');
                await cache.put(url.replace('/standaard/', '/grijs/'), await cache.match(url));
                await cache.delete(url);
                const image = new Image();
                image.src = url;
                await image.decode();
                return image.naturalWidth > 0;
            }
            """, tile));
        await _page.GetByLabel("Naam").FillAsync("Zonder internet");
        await ClickAsync("Bewaren");
        await Expect(Heading("Zonder internet")).ToBeVisibleAsync();

        await ClickLinkAsync("Instellingen en back-up");
        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await UnfoldAsync("Offline tekenen");
        await ClickAsync("Verwijderen");
        await Expect(saved).Not.ToBeVisibleAsync();
        Assert.Equal(0, await _page.EvaluateAsync<int>("caches.open('offline-map').then(cache => cache.keys()).then(keys => keys.length)"));
        await _context.SetOfflineAsync(false);
    }

    [Fact]
    public async Task Interval_schedule_is_shown_on_the_route()
    {
        await FakeMapAsync();
        await OpenAsync("schemas/nieuw");
        await _page.GetByLabel("Naam").FillAsync("Honderdjes");
        await _page.GetByLabel("Warming-up").FillAsync("");
        await _page.GetByLabel("Cooling-down").FillAsync("");
        await _page.GetByLabel("Aantal herhalingen").FillAsync("2");
        foreach (var (block, meters) in new[] { ("Blok 1", "100"), ("Blok 2", "50") })
        {
            var group = _page.GetByRole(AriaRole.Group, new() { Name = block });
            await group.GetByLabel("Gemeten in").SelectOptionAsync("meters");
            await group.GetByLabel("Lengte").FillAsync(meters);
        }

        await ClickAsync("Bewaren");
        await Expect(_page.GetByText("2 × (tempo 100 m, herstel 50 m)")).ToBeVisibleAsync();
        await OpenAsync("routes/nieuw");
        await OpenMapAsync();
        await TapAsync(3, 3);
        await TapAsync(5, 3);
        await ExpectDrawnAsync(Streets(rows: 2, columns: 0));
        await _page.GetByLabel("Naam").FillAsync("Rechtdoor");
        await ClickAsync("Bewaren");

        await _page.GetByLabel("Intervalschema op de kaart").SelectOptionAsync("Honderdjes");
        await Expect(_page.GetByRole(AriaRole.Application, new() { Name = "Kaart van Rechtdoor met Honderdjes" })).ToBeVisibleAsync();
        await ExpectBlocksAsync(fast: 2, easy: 2);
        await Expect(_page.GetByRole(AriaRole.List, new() { Name = "Kleuren op de kaart" })).ToHaveTextAsync(new Regex(@"^\s*Tempo\s*Herstel\s*Zonder schema\s*$"));
        await UnfoldAsync("Schema klaar na ± 0,3 km");
        await Expect(_page.GetByText("Het schema is klaar na ongeveer 0,3 km.")).ToBeVisibleAsync();
        await Expect(_page.Locator(".block-list li").Nth(2)).ToHaveTextAsync("Tempo 100 m: van 0,15 tot 0,25 km");

        // Schema en route gaan samen mee naar het lopen, en de blokken schuiven mee met de loper.
        await MoveToAsync(3, 3);
        await ClickLinkAsync("Route lopen");
        await ExpectBlocksAsync(fast: 2, easy: 2);
        await ClickAsync("Start");
        await Expect(Block("Tempo")).ToBeVisibleAsync();
        for (var i = 1; i <= 4; i++)
        {
            await Task.Delay(1_100, TestContext.Current.CancellationToken);
            await MoveToAsync(3 + (i * 0.045), 3);
        }

        await Expect(_page.Locator(".block-list li").First).ToHaveTextAsync(new Regex(@"^Tempo 100 m: van 0,0[34] tot 0,(09|10) km$"));
        await ExpectBlocksAsync(fast: 2, easy: 2);
        await HoldPauseAsync();
        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await ClickAsync("Weggooien");
        await _page.GetByRole(AriaRole.Combobox, new() { Name = "Intervalschema" }).SelectOptionAsync("Geen");
        await ExpectBlocksAsync(fast: 0, easy: 0);
    }

    [Fact]
    public async Task Estimated_paces_can_be_changed_and_put_back()
    {
        await FakeMapAsync();
        await OpenAsync("instellingen");
        await UnfoldAsync("Geschat tempo");
        var (easy, fast) = (_page.GetByLabel("Rustig per km"), _page.GetByLabel("Tempo per km"));
        await Expect(easy).ToHaveValueAsync("6:30");
        await Expect(fast).ToHaveValueAsync("5:31");
        await easy.FillAsync("4:00");
        await ClickAsync("Tempo's bewaren");
        await Expect(_page.GetByText("Heb je ze omgedraaid?")).ToBeVisibleAsync();
        await easy.FillAsync("hard");
        await ClickAsync("Tempo's bewaren");
        await Expect(_page.GetByText("Vul minuten per kilometer in")).ToBeVisibleAsync();
        await easy.FillAsync("5:00");
        await fast.FillAsync("4:00");
        await ClickAsync("Tempo's bewaren");
        await Expect(_page.GetByText("Bewaard.", new() { Exact = true })).ToBeVisibleAsync();

        // De melding gaat weg bij een wijziging, maar de knop blijft onder de vinger.
        await easy.FillAsync("5:10");
        await ClickAsync("Tempo's bewaren");
        await Expect(_page.GetByText("Bewaard.", new() { Exact = true })).ToBeVisibleAsync();
        await easy.FillAsync("5.00");
        await ClickAsync("Tempo's bewaren");
        await Expect(_page.GetByText("Bewaard.", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(easy).ToHaveValueAsync("5:00");

        await OpenAsync("schemas/nieuw");
        await _page.GetByLabel("Naam").FillAsync("Minuutjes");
        await _page.GetByLabel("Warming-up").FillAsync("");
        await _page.GetByLabel("Cooling-down").FillAsync("");
        await _page.GetByLabel("Aantal herhalingen").FillAsync("1");
        await _page.GetByRole(AriaRole.Group, new() { Name = "Blok 2" }).GetByLabel("Lengte").FillAsync("1:00");
        await ClickAsync("Bewaren");
        await Expect(_page.GetByText("tempo 1:00, herstel 1:00 · totaal 2:00")).ToBeVisibleAsync();

        // Een andere instelling aanpassen laat de tempo's staan.
        await OpenAsync("routes/nieuw");
        await ClickAsync("Kaart aanzetten");
        await _page.GetByLabel("Of begin met een GPX-bestand").SetInputFilesAsync(GpxFile("Rondje plas", 5_310, withTime: false));
        await ExpectDrawnAsync(5_310);
        await ClickAsync("Bewaren");
        await _page.GetByLabel("Intervalschema op de kaart").SelectOptionAsync("Minuutjes");
        var blocks = _page.Locator(".block-list li");
        await Expect(blocks.Nth(0)).ToHaveTextAsync("Tempo 1:00: van 0,00 tot 0,25 km");
        await Expect(blocks.Nth(1)).ToHaveTextAsync("Herstel 1:00: van 0,25 tot 0,45 km");

        await UnfoldAsync("Schema klaar na");
        await ClickLinkAsync("Tempo's aanpassen");
        await Expect(easy).ToBeInViewportAsync();
        await Expect(easy).ToHaveValueAsync("5:00");
        await Expect(fast).ToHaveValueAsync("4:00");
        await ClickAsync("Standaard gebruiken");
        await Expect(easy).ToHaveValueAsync("6:30");
        await ReloadAsync();
        await Expect(fast).ToHaveValueAsync("5:31");
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Standaard gebruiken" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Weather_at_the_start_is_shown_only_after_it_is_turned_on()
    {
        const string now = "Het weer nu: 11 graden, wind uit het zuidwesten, kracht 4 (matig). Komend uur: 1,5 mm regen.";
        await FakeMapAsync();
        await FakeWeatherAsync(new Precipitation(1.5, 0));
        await OpenAsync("routes/nieuw");
        await ClickAsync("Kaart aanzetten");
        await _page.GetByLabel("Of begin met een GPX-bestand").SetInputFilesAsync(GpxFile("Rondje plas", 5_310, withTime: false));
        await ExpectDrawnAsync(5_310);
        await ClickAsync("Bewaren");

        await UnfoldAsync("Weer bij de start");
        Assert.DoesNotContain(_foreignRequests, IsWeather);
        await ClickAsync("Weer tonen");
        await Expect(_page.Locator(".weathermap").GetByRole(AriaRole.Img, new() { Name = now, Exact = true })).ToBeVisibleAsync();
        await Expect(_page.GetByText("Bij de start van de route valt 9,0 mm regen.")).ToBeVisibleAsync();

        // Precies op het hele uur zijn het er 6, anders hoort het uur dat al begonnen is er ook bij.
        var chart = _page.GetByRole(AriaRole.Group, new() { Name = "Neerslag per uur" });
        var hours = chart.GetByRole(AriaRole.Img, new() { NameRegex = new(@"^\d\d:00–\d\d:00: 1,5 mm regen$") });
        Assert.InRange(await hours.CountAsync(), 6, 7);

        // Dezelfde plek vraagt de app niet nog eens op, en de weerdienst krijgt hem niet precies.
        await ClickLinkAsync("Route lopen");
        await Expect(_page.Locator(".livemap").GetByRole(AriaRole.Img, new() { Name = now, Exact = true })).ToBeVisibleAsync();
        Assert.Matches(@"\?latitude=\d+(\.\d{1,2})?&longitude=\d+(\.\d{1,2})?&", Assert.Single(_foreignRequests, IsWeather));

        await _page.GetByRole(AriaRole.Combobox, new() { Name = "Route volgen" }).SelectOptionAsync("Geen");
        await UnfoldAsync("Neerslag");
        await Expect(_page.GetByText("Op je locatie valt 9,0 mm regen.")).ToBeVisibleAsync();

        // Deze pagina tekent zichzelf elke seconde opnieuw; wat je aanwijst, blijft staan.
        await hours.Nth(3).ClickAsync();
        await _page.WaitForTimeoutAsync(1_500);
        await Expect(chart.Locator(".tip")).ToContainTextAsync("1,5 mm regen");

        // Deze staven komen tot de bovenkant van de as, en ook dan bedekt het vakje ze niet.
        var tip = await chart.Locator(".tip rect").BoundingBoxAsync();
        var bar = await chart.Locator(".current .bar").BoundingBoxAsync();
        Assert.True(tip!.Y + tip.Height < bar!.Y, $"Het vakje eindigt op {tip.Y + tip.Height}, de staaf begint op {bar.Y}.");

        MapOffline = true;
        await ReloadAsync();
        await UnfoldAsync("Neerslag");
        await Expect(_page.GetByText("Het weer is nu niet op te halen. Kijk of je internet hebt.")).ToBeVisibleAsync();
        MapOffline = false;
        await ClickAsync("Opnieuw proberen");
        await Expect(_page.GetByRole(AriaRole.Img, new() { Name = now, Exact = true })).ToBeVisibleAsync();

        await _page.GotoAsync(site.Url + "instellingen");
        var setting = _page.GetByLabel("Weer bij de start tonen");
        await Expect(setting).ToBeCheckedAsync();
        await setting.UncheckAsync();
        await _page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" }).GetByRole(AriaRole.Link, new() { Name = "Opnemen" }).ClickAsync();
        await UnfoldAsync("Weer bij de start");
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Weer tonen" })).ToBeVisibleAsync();
    }

    private static TrackPoint Crossing(double row, double column) =>
        new(PdokFiles.South + (row * PdokFiles.Step), PdokFiles.West + (column * PdokFiles.Step));

    /// <summary>Lengte van een weg over zoveel straten.</summary>
    private static double Streets(int rows, int columns) =>
        (rows * Geo.Distance(Crossing(4, 4), Crossing(5, 4))) + (columns * Geo.Distance(Crossing(4, 4), Crossing(4, 5)));

    /// <summary>Een tik zit er hooguit een paar meter naast; de app toont tientallen meters.</summary>
    private static Regex DistanceText(double meters, double margin = 10) => new($"({Distances(meters, margin)})");

    private static Regex LeftText(string name, double meters) => new($"^{name}: nog ({Distances(meters, 10)})$");

    private static string Distances(double meters, double margin) =>
        string.Join('|', Enumerable.Range(0, (int)(margin / 5 * 2) + 1).Select(i => Dutch.Kilometers(Math.Max(0, meters - margin + (i * 5)))).Distinct());

    private bool IsAllowedMapRequest(string url) =>
        (_mapAllowed && (url.StartsWith("https://api.pdok.nl/", StringComparison.Ordinal) || url.StartsWith("https://service.pdok.nl/", StringComparison.Ordinal)))
        || (_weatherAllowed && IsWeather(url));

    private static bool IsWeather(string url) => url.StartsWith("https://api.open-meteo.com/", StringComparison.Ordinal);

    private bool IsExpectedMapError(IConsoleMessage message) =>
        _wasOffline && (message.Text.Contains("net::ERR_INTERNET_DISCONNECTED", StringComparison.Ordinal)
            || (message.Text.Contains("net::ERR_FAILED", StringComparison.Ordinal) && IsAllowedMapRequest(message.Location)));

    /// <summary>Geeft zelf antwoord op alles wat de app aan de weerdienst vraagt: elk uur hetzelfde.</summary>
    private async Task FakeWeatherAsync(Precipitation perHour)
    {
        _weatherAllowed = true;
        await KeepRequestsVisibleAsync();
        await _context.RouteAsync(new Regex(@"^https://api\.open-meteo\.com/"), route =>
        {
            return MapOffline
                ? route.AbortAsync(RequestAbortErrorCode.InternetDisconnected)
                : route.FulfillAsync(new()
                {
                    BodyBytes = WeatherFiles.Bytes(route.Request.Url.Contains("forecast_days", StringComparison.Ordinal)
                        ? WeatherFiles.TwoWeeks(DateTimeOffset.UtcNow, 8.4, 4.6, perHour)
                        : WeatherFiles.Forecast(DateTimeOffset.UtcNow, [.. Enumerable.Repeat(perHour, 10)])),
                    ContentType = "application/json",
                    Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*", ["Cache-Control"] = "no-store" },
                });
        });
    }

    /// <summary>Geeft zelf antwoord op alles wat de app aan PDOK vraagt.</summary>
    private async Task FakeMapAsync()
    {
        _mapAllowed = true;
        await KeepRequestsVisibleAsync();
        var pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        var heights = PdokFiles.Heights(80, 80, 4.280, 52.030, 0.0005, (column, row) => (column / 4f) + (row / 8f));
        await _context.RouteAsync(new Regex(@"^https://[a-z]+\.pdok\.nl/"), route =>
        {
            MapOffline |= Interlocked.Decrement(ref _mapAnswers) < 0;
            var url = route.Request.Url;
            var (body, type) = url switch
            {
                _ when url.Contains("/brt-top10nl/", StringComparison.Ordinal) => (PdokFiles.Bytes(PdokFiles.Paths()), "application/geo+json"),
                _ when url.Contains("/locatieserver/", StringComparison.Ordinal) => (PdokFiles.Bytes(PdokFiles.Place("Proefstraat, Testdorp", Found.Latitude, Found.Longitude)), "application/json"),
                _ when url.Contains("/ahn/", StringComparison.Ordinal) => (heights, "image/tiff"),
                _ => (pixel, "image/png"),
            };
            return MapOffline
                ? route.AbortAsync(RequestAbortErrorCode.InternetDisconnected)
                : route.FulfillAsync(new() { BodyBytes = body, ContentType = type, Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*" } });
        });
    }

    /// <summary>
    /// Buiten Chromium ziet Playwright niet wat er langs een service worker gaat. De app zou dan het echte weer en de
    /// echte kaart ophalen, dus daar doen deze tests het zonder.
    /// </summary>
    private async Task KeepRequestsVisibleAsync()
    {
        if (!site.IsChromium)
        {
            await _context.AddInitScriptAsync("ServiceWorkerContainer.prototype.register = () => new Promise(() => { });");
        }
    }

    /// <summary>Al het internet weg, of zonder service worker alleen de kaart en het weer.</summary>
    private async Task LoseConnectionAsync()
    {
        MapOffline = true;
        if (site.IsChromium)
        {
            await WaitForOfflineAsync();
            await _context.SetOfflineAsync(true);
        }
    }

    /// <summary>Zet de kaart aan en zoekt een plaats, zodat het beeld vastligt.</summary>
    private async Task OpenMapAsync()
    {
        await ClickAsync("Kaart aanzetten");
        await Expect(Map).ToBeVisibleAsync();
        await _page.GetByLabel("Zoek een plaats of straat").FillAsync("Proefstraat");
        await ClickAsync("Zoek");
        await ClickAsync("Proefstraat, Testdorp");
        await Expect(_page.GetByRole(AriaRole.List, new() { Name = "Gevonden plaatsen" })).Not.ToBeVisibleAsync();

        const double around = 0.004;
        var box = await ScrollToMapAsync();
        _window = MapWindow.Fit(
            [new TrackPoint(Found.Latitude - around, Found.Longitude - around), new TrackPoint(Found.Latitude + around, Found.Longitude + around)],
            box.Width,
            box.Height);
    }

    private async Task<LocatorBoundingBoxResult> ScrollToMapAsync()
    {
        // Het vak om de kaart: bij de SVG zelf schuift WebKit te ver door.
        await Map.EvaluateAsync("map => map.parentElement.scrollIntoView({ block: 'center', behavior: 'instant' })");
        return (await Map.BoundingBoxAsync())!;
    }

    /// <summary>Waar een kruising op het scherm staat.</summary>
    private async Task<(float X, float Y)> PlaceAsync(double row, double column)
    {
        var box = await ScrollToMapAsync();
        var (x, y) = _window.Project(Crossing(row, column));
        Assert.InRange(x, 1, box.Width - 1);
        Assert.InRange(y, 1, box.Height - 1);
        return ((float)(box.X + x), (float)(box.Y + y));
    }

    private async Task TapAsync(double row, double column)
    {
        var before = await Stops.CountAsync();
        var (x, y) = await PlaceAsync(row, column);
        await _page.Mouse.ClickAsync(x, y);
        await Expect(Stops).ToHaveCountAsync(before + 1);
    }

    private Task ClickStopAsync(int index) => Stops.Nth(index).Locator(".hit").ClickAsync();

    private async Task DragStopAsync(int index, double row, double column)
    {
        var (toX, toY) = await PlaceAsync(row, column);
        var box = (await Stops.Nth(index).Locator(".dot").BoundingBoxAsync())!;
        await _page.Mouse.MoveAsync(box.X + (box.Width / 2), box.Y + (box.Height / 2));
        await _page.Mouse.DownAsync();
        await _page.Mouse.MoveAsync((box.X + toX) / 2, (box.Y + toY) / 2);
        await _page.Mouse.MoveAsync(toX, toY);
        await _page.Mouse.UpAsync();
    }

    private static async Task FingersAsync(ICDPSession touch, string type, float x, float y, float apart) =>
        await touch.SendAsync("Input.dispatchTouchEvent", new()
        {
            ["type"] = type,
            ["touchPoints"] = new object[] { new { x = x - apart, y, id = 1 }, new { x = x + apart, y, id = 2 } },
        });

    private Task MoveToAsync(double row, double column)
    {
        var place = Crossing(row, column);
        return _context.SetGeolocationAsync(new() { Latitude = (float)place.Latitude, Longitude = (float)place.Longitude, Accuracy = 5 });
    }

    private async Task ExpectBlocksAsync(int fast, int easy)
    {
        await Expect(_page.Locator(".livemap path.fast")).ToHaveCountAsync(fast);
        await Expect(_page.Locator(".livemap path.easy")).ToHaveCountAsync(easy);
    }

    /// <summary>Zoomt in op het midden, en legt vast wat er dan in beeld is.</summary>
    private async Task ZoomInAsync(int zoom)
    {
        var box = await ScrollToMapAsync();
        for (var tiles = _page.Locator($".livemap [data-zoom='{zoom}']"); await tiles.CountAsync() == 0;)
        {
            await ClickAsync("Inzoomen");
        }

        _window = MapWindow.Around(Found, zoom, box.Width, box.Height);
    }

    private Task ExpectDrawnAsync(double meters) =>
        Expect(_page.Locator(".livemap [role=status]")).ToHaveTextAsync(DistanceText(meters));

    // Een vinger blijft even op de knop. Schuift de knop intussen weg, dan gaat de tik verloren, en dat moet een test merken.
    private Task ClickAsync(string button) => _page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync(new() { Delay = 100 });

    private Task ClickLinkAsync(string link) => _page.GetByRole(AriaRole.Link, new() { Name = link, Exact = true }).ClickAsync();
}
