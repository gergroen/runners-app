using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Planning;
using RunnersApp.Core.Storage;
using static Microsoft.Playwright.Assertions;

namespace RunnersApp.E2E.Tests;

/// <summary>Het scherm tijdens het lopen, en alles eromheen: planning, weekdoel, schoenen, schema's en back-up.</summary>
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
        await Expect(_page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" })).ToHaveCountAsync(0);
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
        await Expect(_page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" })).ToHaveCountAsync(0);
        await HoldPauseAsync();
        await Expect(_page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" })).ToBeVisibleAsync();

        // Verder begint net als Start bovenaan.
        await _page.EvaluateAsync("scrollTo(0, document.documentElement.scrollHeight)");
        await ClickAsync("Verder");
        await Expect(_page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" })).ToHaveCountAsync(0);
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
    public async Task Run_screen_fills_the_display_ignores_back_and_goes_dark_for_a_pocket()
    {
        var openen = _page.GetByRole(AriaRole.Button, new() { Name = "Openen" });
        var pauze = _page.GetByRole(AriaRole.Button, new() { Name = "Pauze" });
        await FakeWalkAsync();
        await OpenAsync();
        await ClickLinkAsync("Opnemen");
        await ClickAsync("Start");
        await WalkAsync(seconds: 60, metersPerSecond: 3);
        await ExpectFilledAsync(true);

        // Terug in de geschiedenis, zoals een veeg op een iPhone, en daarna de knop van Android. Escape is in Chrome dezelfde.
        await _page.EvaluateAsync("history.back()");
        await _page.WaitForTimeoutAsync(500);
        await Expect(pauze).ToBeVisibleAsync();
        Assert.EndsWith("/opnemen", _page.Url, StringComparison.Ordinal);
        if (await _page.EvaluateAsync<bool>("'CloseWatcher' in window"))
        {
            // Volgens de webstandaard sluit de eerste keer alleen het hele scherm. Een browser zonder venster slaat dat soms over.
            await _page.Keyboard.PressAsync("Escape");
            for (var i = 0; i < 3; i++)
            {
                await _page.EvaluateAsync("document.querySelector('.hold').classList.remove('refused')");
                await _page.Keyboard.PressAsync("Escape");
                await Expect(pauze).ToHaveClassAsync(new Regex("refused"));
            }
        }

        // In de broekzak telt de loop door, en doet aanraken niets.
        var place = (await pauze.BoundingBoxAsync())!;
        await ClickAsync("Broekzak");
        await Expect(openen).ToBeVisibleAsync();
        await Expect(pauze).ToHaveCountAsync(0);
        await ExpectFilledAsync(true);
        await _page.Mouse.MoveAsync(place.X + 20, place.Y + 20);
        await _page.Mouse.DownAsync();
        await _page.WaitForTimeoutAsync(900);
        await _page.Mouse.UpAsync();
        await _page.EvaluateAsync("history.back()");
        await openen.ClickAsync(new() { Delay = 900 });
        await WalkAsync(seconds: 60, metersPerSecond: 3);
        await Expect(_page.GetByRole(AriaRole.Region, new() { Name = "Broekzak" }).GetByText(new Regex("^0,3[4-6] km$"))).ToBeVisibleAsync();

        // Wat eroverheen wrijft is geen vinger die blijft liggen.
        await openen.HoverAsync();
        await _page.Mouse.DownAsync();
        await _page.Mouse.MoveAsync(20, 20);
        await _page.WaitForTimeoutAsync(1_700);
        await _page.Mouse.UpAsync();
        await Expect(openen).ToBeVisibleAsync();

        await openen.ClickAsync(new() { Delay = 1_800 });
        await Expect(pauze).ToBeVisibleAsync();
        await Expect(openen).ToHaveCountAsync(0);
        await Expect(Heading("Loop opnemen")).ToBeFocusedAsync();
        await ExpectFilledAsync(true);

        // De telefoon ging toch op slot: twee minuten zonder GPS.
        await Expect(_page.GetByText("De GPS was")).ToHaveCountAsync(0);
        await _page.EvaluateAsync("window.skip(120, 3)");
        await WalkAsync(seconds: 10, metersPerSecond: 3);
        await Expect(_page.GetByText(new Regex("^De GPS was 2:0[0-9] weg"))).ToBeVisibleAsync();

        // Gepauzeerd is alles weer gewoon: het hele scherm hoeft niet meer, en terug gaat terug.
        await HoldPauseAsync();
        await Expect(_page.GetByText(new Regex("^De GPS was 2:0[0-9] weg"))).ToBeVisibleAsync();
        await ExpectFilledAsync(false);
        await _page.EvaluateAsync("history.back()");
        await Expect(_page.GetByText("Je opname is nog bezig.")).ToBeVisibleAsync();
    }

    /// <summary>De app maakte een tijd trainingsplannen. Wat toen is ingepland, blijft bruikbaar en kan in een keer weg.</summary>
    [Fact]
    public async Task Runs_from_an_old_training_plan_still_work_and_can_be_removed()
    {
        var training = Guid.CreateVersion7();
        PlannedRun Run(string name, TimeSpan away, int week) => new()
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            StartsAt = DateTimeOffset.Now + away,
            Advice = "Tempo is rustig hardlopen.",
            Plan = PlanTemplate.Find("beginnen")!.Plan,
            Training = new TrainingStep(training, "5km", week),
        };
        var own = Run("Zelf gepland", TimeSpan.FromDays(3), 1) with { Training = null };
        var backup = new Backup
        {
            ExportedAt = DateTimeOffset.Now,
            PlannedRuns = [Run("Eerste", TimeSpan.FromHours(1), 1), Run("Tweede", TimeSpan.FromDays(2), 1), own],
        };
        await FakeWalkAsync();
        await OpenAsync("instellingen");
        await UnfoldAsync("Back-up");
        await _page.GetByLabel("Back-up terugzetten").SetInputFilesAsync(new FilePayload { Name = "backup.json", MimeType = "application/json", Buffer = Encoding.UTF8.GetBytes(backup.ToJson()) });
        await Expect(_page.GetByText("3 geplande lopen")).ToBeVisibleAsync();

        // Starten vanuit de planning: het schema zit er al in, en na afloop is de loop afgevinkt.
        await OpenAsync("gepland");
        await Expect(_page.GetByText("Er staan nog 2 lopen uit een trainingsplan.")).ToBeVisibleAsync();
        await _page.Locator(".item").First.ClickAsync();
        await Expect(_page.GetByText("Tempo is rustig hardlopen.")).ToBeVisibleAsync();
        await ClickLinkAsync("Loop starten");
        await Expect(_page.GetByRole(AriaRole.Region, new() { Name = "Geplande loop" })).ToBeVisibleAsync();
        await ClickAsync("Start");
        await Expect(Block("Warming-up")).ToBeVisibleAsync();
        await WalkAsync(seconds: 60, metersPerSecond: 3);

        // De klok is wel echt, en een blok telt pas mee na vijf seconden.
        await _page.WaitForTimeoutAsync(5_500);
        await HoldPauseAsync();
        await ClickAsync("Afronden en bewaren");
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Eerste" })).ToBeVisibleAsync();
        await UnfoldAsync("Blokken");
        await Expect(_page.GetByRole(AriaRole.Cell, new() { Name = "Warming-up" })).ToBeVisibleAsync();

        await OpenAsync("gepland");
        await Expect(_page.GetByText("Er staat nog 1 loop uit een trainingsplan.")).ToBeVisibleAsync();
        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await ClickAsync("Trainingsplan weghalen");
        await Expect(_page.GetByText("uit een trainingsplan")).ToHaveCountAsync(0);
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Zelf gepland" })).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Tweede" })).ToHaveCountAsync(0);

        // Wat gelopen is, blijft. Hoort het er toch niet bij, dan kan het los.
        await _page.GetByText("Geweest (1)").ClickAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Eerste" }).ClickAsync();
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
        // Schema's staan bij de routes, onder hetzelfde tabblad.
        var tab = _page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" }).GetByRole(AriaRole.Link, new() { Name = "Routes" });
        await OpenAsync();
        await tab.ClickAsync();
        await ClickLinkAsync("Intervalschema's");
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Intervalschema's" })).ToHaveAttributeAsync("aria-current", "page");
        await Expect(tab).ToHaveClassAsync("active");
        await _page.GetByRole(AriaRole.Link, new() { Name = "Piramide" }).ClickAsync();
        await Expect(_page.GetByLabel("Naam")).ToHaveValueAsync("Piramide");
        await Expect(tab).ToHaveClassAsync("active");
        await ClickAsync("Bewaren");
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "Jouw schema's" })).ToBeVisibleAsync();

        // Nog een keer hetzelfde voorbeeld krijgt een naam die vrij is.
        await _page.Locator("a[href*='voorbeeld=piramide']").ClickAsync();
        await Expect(_page.GetByLabel("Naam")).ToHaveValueAsync("Piramide 2");
        await ClickLinkAsync("Annuleren");

        // Een tik op het schema opent het. Vandaar kun je het lopen of plannen.
        var chosen = _page.GetByRole(AriaRole.Combobox, new() { Name = "Intervalschema" }).Locator("option:checked");
        await OwnPlan("Piramide").ClickAsync();
        await ClickLinkAsync("Loop plannen");
        await Expect(chosen).ToHaveTextAsync("Piramide");
        await _page.GoBackAsync();
        await ClickLinkAsync("Lopen");
        await Expect(Heading("Loop opnemen")).ToBeVisibleAsync();
        await Expect(chosen).ToHaveTextAsync("Piramide");
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Schema kiezen of maken" })).ToHaveCountAsync(0);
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
        window.skip = (seconds, speed) => {
          place.latitude += seconds * speed / 111_195;
          place.at += seconds * 1000;
        };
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

    /// <summary>Of de app het hele scherm vult. Niet elke browser kan dat.</summary>
    private async Task ExpectFilledAsync(bool isFilled)
    {
        if (await _page.EvaluateAsync<bool>("document.fullscreenEnabled === true"))
        {
            await Expect(_page.Locator("html:fullscreen")).ToHaveCountAsync(isFilled ? 1 : 0);
        }
    }

    private async Task WalkAsync(int seconds, double metersPerSecond) =>
        await _page.EvaluateAsync(string.Create(CultureInfo.InvariantCulture, $"window.walk({seconds}, {metersPerSecond})"));

    private async Task<string[]> SpokenAsync() => [.. (await _page.EvaluateAsync<string[]>("window.spoken")).Where(text => text.Trim().Length > 0)];
}
