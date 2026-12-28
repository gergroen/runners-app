using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace RunnersApp.E2E.Tests;

/// <summary>Het scherm tijdens het lopen, en alles eromheen: trainingsplan, weekdoel, schoenen en back-up.</summary>
public sealed partial class AppTests
{
    [Fact]
    public async Task Run_screen_stops_the_clock_speaks_and_only_pauses_when_held()
    {
        await FakeWalkAsync();
        await OpenAsync("opnemen");
        await UnfoldAsync("Hulp onderweg");
        await ClickAsync("Stem testen");
        Assert.Equal("3 kilometer. Laatste kilometer: 5 minuten 42. Totaal: 17 minuten 20.", (await SpokenAsync())[^1]);

        // Ook wie onderaan de keuzes op Start tikt, ziet meteen de cijfers.
        await _page.EvaluateAsync("scrollTo(0, document.documentElement.scrollHeight)");
        Assert.NotEqual(0, await _page.EvaluateAsync<double>("scrollY"));
        await ClickAsync("Start");
        await Expect(_page.GetByRole(AriaRole.Navigation)).ToHaveCountAsync(0);
        await Expect(_page.GetByRole(AriaRole.Timer)).ToBeInViewportAsync(new() { Ratio = 1 });

        await WalkAsync(seconds: 350, metersPerSecond: 3);
        await Expect(_page.GetByText(new Regex("^1,0[3-6] km$"))).ToBeVisibleAsync();
        await Expect(_page.GetByText(new Regex("^5:[34][0-9] /km$"))).ToBeVisibleAsync();
        Assert.StartsWith("1 kilometer. In ", (await SpokenAsync())[^1], StringComparison.Ordinal);

        // Bij een stoplicht staat de klok stil, en daarna loopt hij vanzelf weer.
        await WalkAsync(seconds: 25, metersPerSecond: 0);
        await Expect(_page.GetByText("Tijd staat stil")).ToBeVisibleAsync();
        await WalkAsync(seconds: 25, metersPerSecond: 3);
        await Expect(_page.GetByText("Tijd staat stil")).ToHaveCountAsync(0);

        // Een korte tik is een mouw of een regendruppel.
        await ClickAsync("Pauze ingedrukt houden");
        await Expect(_page.GetByRole(AriaRole.Navigation)).ToHaveCountAsync(0);
        await HoldPauseAsync();
        await Expect(_page.GetByRole(AriaRole.Navigation)).ToBeVisibleAsync();

        // Verder begint net als Start bovenaan.
        await _page.EvaluateAsync("scrollTo(0, document.documentElement.scrollHeight)");
        await ClickAsync("Verder");
        await Expect(_page.GetByRole(AriaRole.Navigation)).ToHaveCountAsync(0);
        await Expect(_page.GetByRole(AriaRole.Timer)).ToBeInViewportAsync(new() { Ratio = 1 });
        await HoldPauseAsync();
        await _page.GetByLabel("Naam").FillAsync("Met de stem");
        await ClickAsync("Afronden en bewaren");

        await Expect(Heading("Met de stem")).ToBeVisibleAsync();
        var pace = _page.GetByRole(AriaRole.Img, new() { NameRegex = new Regex("^Tempo over de afstand") });
        await Expect(pace).ToBeVisibleAsync();
        await pace.ClickAsync();
        await Expect(_page.GetByText(new Regex("^Bij 0,[4-7] km$"))).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Training_plan_is_scheduled_run_and_ticked_off()
    {
        await FakeWalkAsync();
        await OpenAsync("trainingsplan");
        await _page.GetByText("Van 5 naar 10 kilometer").ClickAsync();
        await _page.GetByText("Naar 5 kilometer").ClickAsync();
        await _page.GetByLabel("wo", new() { Exact = true }).CheckAsync();
        await ClickAsync("Inplannen");
        await Expect(_page.GetByText("Kies 3 dagen")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Plan stoppen" })).ToHaveCountAsync(0);
        await _page.GetByLabel("wo", new() { Exact = true }).UncheckAsync();
        await ClickAsync("Inplannen");
        await Expect(_page.GetByText("Week 1 van 9. 0 van de 27 lopen gelopen.")).ToBeVisibleAsync();

        var calendar = await File.ReadAllTextAsync(
            (await (await _page.RunAndWaitForDownloadAsync(() => ClickAsync("Alles in je agenda"))).PathAsync())!, TestContext.Current.CancellationToken);
        Assert.Equal(27, Regex.Count(calendar, "BEGIN:VEVENT"));
        Assert.Equal(27, Regex.Count(calendar, "TRIGGER:-PT60M|TRIGGER:-PT1H"));

        // Starten vanuit de planning: het schema zit er al in, en na afloop is de loop afgevinkt.
        await _page.Locator(".item").First.ClickAsync();
        await Expect(_page.GetByText("Naar 5 kilometer, week 1 van 9")).ToBeVisibleAsync();
        await ClickLinkAsync("Loop starten");
        await Expect(_page.GetByRole(AriaRole.Region, new() { Name = "Geplande loop" })).ToBeVisibleAsync();
        await ClickAsync("Start");
        await Expect(Block("Warming-up")).ToBeVisibleAsync();
        await WalkAsync(seconds: 60, metersPerSecond: 3);

        // De klok is wel echt, en een blok telt pas mee na vijf seconden.
        await _page.WaitForTimeoutAsync(5_500);
        await HoldPauseAsync();
        await ClickAsync("Afronden en bewaren");
        await Expect(_page.GetByText("week 1 van je trainingsplan")).ToBeVisibleAsync();
        await UnfoldAsync("Blokken");
        await Expect(_page.GetByRole(AriaRole.Cell, new() { Name = "Warming-up" })).ToBeVisibleAsync();

        await OpenAsync("trainingsplan");
        await Expect(_page.GetByText("Week 1 van 9. 1 van de 27 lopen gelopen.")).ToBeVisibleAsync();
        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await ClickAsync("Plan stoppen");
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Inplannen" })).ToBeVisibleAsync();

        // Wat gelopen is, blijft. Hoort het er toch niet bij, dan kan het los.
        await OpenAsync("gepland");
        await _page.GetByText("Geweest (1)").ClickAsync();
        await _page.Locator(".item").ClickAsync();
        await ClickAsync("Toch niet deze");
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Loop starten" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Overview_shows_the_week_goal_shoes_and_asks_for_a_backup()
    {
        await OpenAsync("schoenen");
        await ClickAsync("Paar toevoegen");
        await ClickAsync("Bewaren");
        await Expect(_page.Locator(".problem:visible")).ToHaveTextAsync("Geef het paar een naam, zoals het merk of de kleur.");
        await _page.GetByLabel("Naam").FillAsync("Blauwe");
        await _page.GetByLabel("Al gelopen voor deze app (km)").FillAsync("690");
        await ClickAsync("Bewaren");
        await Expect(_page.GetByText("690 van 700 km · 0 loopjes · bijna aan vervanging toe")).ToBeVisibleAsync();

        foreach (var (name, distance, time) in new[] { ("Een", "5", "25:00"), ("Twee", "4", "24:00"), ("Drie", "3,5", "21:00") })
        {
            await AddManualRunAsync(name, distance, time);
            await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Blauwe" })).ToBeVisibleAsync();
        }

        await ClickLinkAsync("Overzicht");
        await Expect(_page.GetByText("Vorige week liep je niet.")).ToBeVisibleAsync();
        await ClickAsync("Weekdoel kiezen");
        await _page.GetByLabel("Kilometers per week").FillAsync("0,5");
        await ClickAsync("Doel bewaren");
        await Expect(_page.Locator(".problem:visible")).ToHaveTextAsync("Vul kilometers in, van 1 tot 300.");
        await _page.GetByLabel("Kilometers per week").FillAsync("20");
        await ClickAsync("Doel bewaren");
        await Expect(_page.GetByText("Nog 7,5 km tot je weekdoel.")).ToBeVisibleAsync();

        // Drie loopjes zonder back-up is te veel om kwijt te raken.
        await Expect(_page.GetByText("Je hebt 3 loopjes en nog geen back-up.")).ToBeVisibleAsync();
        await _page.RunAndWaitForDownloadAsync(() => ClickAsync("Back-up maken"));
        await Expect(_page.GetByText("Zet het bestand op een plek buiten je telefoon")).ToBeVisibleAsync();
        await ReloadAsync();
        await Expect(_page.GetByText("Nog 7,5 km tot je weekdoel.")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Region, new() { Name = "Back-up" })).ToHaveCountAsync(0);

        await ClickLinkAsync("Statistieken");
        await UnfoldAsync("Geschatte tijden");
        await Expect(_page.GetByRole(AriaRole.Row, new() { Name = "10 km" })).ToContainTextAsync("52:");
        await UnfoldAsync("Schoenen");
        await Expect(_page.GetByText("702 van 700 km · 3 loopjes · tijd voor een nieuw paar")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Example_becomes_an_own_schedule()
    {
        await OpenAsync("schemas");
        await _page.GetByRole(AriaRole.Link, new() { Name = "Piramide" }).ClickAsync();
        await Expect(_page.GetByLabel("Naam")).ToHaveValueAsync("Piramide");
        await ClickAsync("Bewaren");
        await Expect(_page.GetByRole(AriaRole.Combobox, new() { Name = "Intervalschema" }).Locator("option:checked")).ToHaveTextAsync("Piramide");

        // Nog een keer hetzelfde voorbeeld krijgt een naam die vrij is.
        await ClickLinkAsync("Alle schema's");
        await _page.Locator("a.item").Filter(new() { HasText = "Piramide" }).ClickAsync();
        await Expect(_page.GetByLabel("Naam")).ToHaveValueAsync("Piramide 2");
        await ClickLinkAsync("Annuleren");
        await ClickLinkAsync("Piramide lopen");
        await Expect(Heading("Loop opnemen")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Loop_is_suggested_from_the_starting_point()
    {
        await FakeMapAsync();
        await OpenAsync("routes/nieuw");
        await OpenMapAsync();
        await TapAsync(4, 4);
        await _page.GetByLabel("Rondje maken van (km)").FillAsync("1");
        await ClickAsync("Maak een rondje");
        await Expect(_page.Locator(".problem:visible")).ToHaveTextAsync("Vul kilometers in, van 2 tot 30.");
        await _page.GetByLabel("Rondje maken van (km)").FillAsync("2");
        await ClickAsync("Maak een rondje");
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Ander rondje" })).ToBeEnabledAsync(new() { Timeout = 15_000 });
        await Expect(_page.Locator(".livemap .status")).ToHaveTextAsync(new Regex(@"^\s*(1,[6-9]|2,[0-4])\d km\s*$"));
        await ClickAsync("Ongedaan maken");
        await Expect(Stops).ToHaveCountAsync(1);
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Maak een rondje" })).ToBeVisibleAsync();
    }

    /// <summary>Een GPS die de test zelf laat lopen, en een stem die alleen onthoudt wat hij moet zeggen.</summary>
    private async Task FakeWalkAsync() => await _page.AddInitScriptAsync("""
        window.spoken = [];
        const voices = [{ name: 'Proef', lang: 'nl-NL', localService: true }];
        Object.defineProperty(window, 'speechSynthesis', { value: { getVoices: () => voices, speak: words => window.spoken.push(words.text) } });
        window.SpeechSynthesisUtterance = class { constructor(text) { this.text = text; } };
        const place = { latitude: 52.01, longitude: 4.29, at: Date.now() };
        const report = listener => listener({
          coords: { latitude: place.latitude, longitude: place.longitude, accuracy: 5, altitude: 2, speed: place.speed ?? 0 },
          timestamp: place.at,
        });
        let walker = null;
        navigator.geolocation.watchPosition = listener => { walker = listener; report(listener); return 1; };
        navigator.geolocation.clearWatch = () => { walker = null; };
        window.walk = async (seconds, speed) => {
          for (let i = 0; i < seconds; i++) {
            place.speed = speed;
            place.latitude += speed / 111_195;
            place.at += 1000;
            report(walker);
            await new Promise(resolve => setTimeout(resolve));
          }
        };
        """);

    private async Task WalkAsync(int seconds, double metersPerSecond) =>
        await _page.EvaluateAsync(string.Create(CultureInfo.InvariantCulture, $"window.walk({seconds}, {metersPerSecond})"));

    private async Task<string[]> SpokenAsync() => [.. (await _page.EvaluateAsync<string[]>("window.spoken")).Where(text => text.Trim().Length > 0)];
}
