using Microsoft.Playwright;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Sharing;
using static Microsoft.Playwright.Assertions;

namespace RunnersApp.E2E.Tests;

/// <summary>Samen lopen: elke loper heeft een eigen browser, en alleen de link gaat van de een naar de ander.</summary>
public sealed partial class AppTests
{
    /// <summary>Zoveel mogen de fluitjes uit elkaar liggen, ook op een drukke computer.</summary>
    private const double MaxApartMilliseconds = 600;

    [Fact]
    public async Task Group_hears_the_whistle_at_the_same_moment()
    {
        await RecordWhistlesAsync();
        await FakeShareMenuAsync();
        await FakeMapAsync();
        await CreatePlanAsync("Samen snel", warmUp: "", fast: "0:25", easy: "0:40");
        await OpenAsync("routes/nieuw");
        await ClickAsync("Kaart aanzetten");
        await _page.GetByLabel("Of begin met een GPX-bestand").SetInputFilesAsync(GpxFile("Rondje plas", 5_310, withTime: false));
        await ExpectDrawnAsync(5_310);
        await ClickAsync("Bewaren");
        await _page.GetByLabel("Intervalschema op de kaart").SelectOptionAsync("Samen snel");
        await ClickLinkAsync("Route lopen");
        await UnfoldAsync("Samen lopen");
        await Expect(_page.GetByText("Nodig die uit zodra je gestart bent.")).ToBeVisibleAsync();

        // Starten kan altijd meteen, hoe lang de keuzes en de kaart ook zijn.
        await Expect(Button("Start")).ToBeInViewportAsync(new() { Ratio = 1 });
        await ClickAsync("Start");
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToBeInViewportAsync();
        await UnfoldAsync("Samen lopen met een groep");

        // Wie het deelmenu sluit zonder te delen, loopt gewoon alleen verder.
        await _page.EvaluateAsync("window.closeShareMenu = true");
        await ClickAsync("Groep uitnodigen");
        await _page.WaitForFunctionAsync("() => window.shared");
        await Expect(Button("Groep uitnodigen")).ToBeVisibleAsync();
        await Expect(Button("Pauze")).ToBeVisibleAsync();
        await _page.EvaluateAsync("window.closeShareMenu = false; window.shared = null");
        await ClickAsync("Groep uitnodigen");
        await Expect(Block("Groepsloop")).ToBeVisibleAsync();
        await Expect(Button("Pauze")).ToHaveCountAsync(0);
        await Expect(Button("Stoppen")).ToBeVisibleAsync();
        var (_, link) = await SharedAsync();
        Assert.StartsWith(site.Url + "meedoen#", link, StringComparison.Ordinal);

        // Een telefoon met een klok die 40 seconden achterloopt, ziet toch hetzelfde blok aftellen.
        await using var wrong = await NewRunnerAsync();
        var wrongPage = await wrong.NewPageAsync();
        await wrongPage.AddInitScriptAsync("const now = Date.now; Date.now = () => now() - 40_000;");
        await using var other = await NewRunnerAsync();
        var page = await other.NewPageAsync();
        await RecordWhistlesAsync(page);
        await Task.WhenAll(page.GotoAsync(link), wrongPage.GotoAsync(link));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Samen snel", Level = 1 })).ToBeVisibleAsync(new() { Timeout = 15_000 });
        await Expect(page.GetByRole(AriaRole.Img, new() { Name = "Kaart van de route" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Meedoen" }).ClickAsync();
        await Expect(Block("Tempo", page)).ToBeVisibleAsync();
        await Expect(page.GetByText("Rondje plas: nog")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Pauze" })).ToHaveCountAsync(0);
        await Expect(Block("Tempo", wrongPage)).ToBeVisibleAsync();
        Assert.InRange(await SecondsLeftAsync(wrongPage) - await SecondsLeftAsync(_page), -2, 2);

        await Task.WhenAll(
            Expect(Block("Herstel")).ToBeVisibleAsync(new() { Timeout = 26_000 }),
            Expect(Block("Herstel", page)).ToBeVisibleAsync(new() { Timeout = 26_000 }));
        var whistles = await Task.WhenAll(SecondWhistleAsync(_page), SecondWhistleAsync(page));
        Assert.InRange(whistles[0] - whistles[1], -MaxApartMilliseconds, MaxApartMilliseconds);

        // Na een onderbreking haak je weer in waar de groep dan is.
        await page.ReloadAsync();
        await Expect(page.GetByText("Je groepsloop was onderbroken.")).ToBeVisibleAsync(new() { Timeout = 15_000 });
        await Task.Delay(2_000, TestContext.Current.CancellationToken);
        await page.GetByRole(AriaRole.Button, new() { Name = "Verder" }).ClickAsync();
        await Expect(Block("Herstel", page)).ToBeVisibleAsync();
        await Expect(page.GetByText("Rondje plas: nog")).ToBeVisibleAsync();
        Assert.InRange(await SecondsLeftAsync(page) - await SecondsLeftAsync(_page), -2, 2);

        // Stoppen kan wel, en dat is geen pauze: verder gaan kan daarna niet meer.
        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await ClickAsync("Stoppen");
        await Expect(Button("Afronden en bewaren")).ToBeVisibleAsync();
        await Expect(Button("Verder")).ToHaveCountAsync(0);
        await ClickAsync("Weggooien");
        await Expect(Button("Start")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Group_stays_together_with_a_locked_screen()
    {
        await FakeShareMenuAsync();
        await CaptureTrackAsync(_page);
        await CreatePlanAsync("Op slot", warmUp: "0:05", fast: "3:00", easy: "3:00");
        await _page.GetByLabel("Loop ook opnemen").UncheckAsync();
        await _page.GetByLabel("Ook met scherm op slot").CheckAsync();
        await ClickAsync("Start");
        await _page.WaitForFunctionAsync("() => window.track && !track.paused && lockScreen.nexttrack && !lockScreen.pause");

        // De groep begint waar het schema is, ook als de loper al een blok had overgeslagen.
        await ClickAsync("Volgend blok");
        await Expect(Block("Tempo")).ToBeVisibleAsync();
        await ClickAsync("Groep uitnodigen");
        await Expect(Button("Volgend blok")).ToHaveCountAsync(0);
        await _page.WaitForFunctionAsync("() => lockScreen.pause && !lockScreen.nexttrack");
        var (text, link) = await SharedAsync();
        Assert.StartsWith("Loop mee met Op slot, gestart om ", text, StringComparison.Ordinal);

        // Je eigen link openen stoort de loop niet.
        var again = await _context.NewPageAsync();
        await again.GotoAsync(link);
        await Expect(again.GetByText("Op dit apparaat staat al een loop open.")).ToBeVisibleAsync(new() { Timeout = 15_000 });
        await again.CloseAsync();

        await using var other = await NewRunnerAsync();
        var page = await other.NewPageAsync();
        await CaptureTrackAsync(page);
        await page.GotoAsync(site.Url + "meedoen#kapot");
        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Deze link werkt niet", new() { Timeout = 15_000 });
        await page.GetByLabel("Link").FillAsync("Kom je ook?");
        await page.GetByRole(AriaRole.Button, new() { Name = "Openen" }).ClickAsync();
        await Expect(page.GetByText("Hierin staat geen link van een groepsloop.")).ToBeVisibleAsync();
        await page.GetByLabel("Link").FillAsync($"{text}\n{link}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Openen" }).ClickAsync();
        await page.GetByLabel("Loop ook opnemen").UncheckAsync();
        await page.GetByLabel("Ook met scherm op slot").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Meedoen" }).ClickAsync();
        await Expect(Block("Tempo", page)).ToBeVisibleAsync();
        await ExpectSoundTogetherAsync(page);

        // Een telefoontje zet het geluid stil, maar niet het schema.
        await page.EvaluateAsync("track.pause()");
        await Expect(page.GetByText("Het fluitje staat stil.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Verder" })).ToHaveCountAsync(0);
        await Task.Delay(1_500, TestContext.Current.CancellationToken);
        await page.GetByRole(AriaRole.Button, new() { Name = "Geluid weer aan" }).ClickAsync();
        await Expect(page.GetByText("Het fluitje staat stil.")).ToHaveCountAsync(0);
        await ExpectSoundTogetherAsync(page);

        // Terugspoelen op het vergrendelscherm helpt niet.
        await page.EvaluateAsync("track.currentTime = 0");
        await ExpectSoundTogetherAsync(page);

        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Stoppen" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Start" })).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("() => !track.hasAttribute('src') && !lockScreen.pause && !lockScreen.nexttrack");
        await UnfoldAsync("Samen lopen", page);
        await page.GetByRole(AriaRole.Link, new() { Name = "Meedoen met een groep" }).ClickAsync();
        var over = GroupRun.Create(DateTimeOffset.UtcNow.AddHours(-1), new() { Id = Guid.Empty, Name = "Gisteren", Repeats = 1, Blocks = [new(BlockKind.Fast, TimeSpan.FromMinutes(1))] }, null, null);
        await page.GetByLabel("Link").FillAsync($"{site.Url}meedoen#{ShareCodec.EncodeGroup(over)}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Openen" }).ClickAsync();
        await Expect(page.GetByText("Deze groepsloop is al klaar.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Meedoen" })).ToHaveCountAsync(0);
    }

    private ILocator Button(string name) => _page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    private async Task FakeShareMenuAsync() => await _page.AddInitScriptAsync("""
        navigator.share = async data => {
          window.shared = data;
          if (window.closeShareMenu) throw new DOMException('Gesloten', 'AbortError');
        };
        """);

    /// <returns>Wat er naar het deelmenu ging. Dat duurt even: de app vergelijkt eerst de klok.</returns>
    private async Task<(string Text, string Link)> SharedAsync()
    {
        await _page.WaitForFunctionAsync("() => window.shared");
        return (await _page.EvaluateAsync<string>("window.shared.text"), await _page.EvaluateAsync<string>("window.shared.url"));
    }

    /// <summary>Een andere loper, met een eigen telefoon.</summary>
    private Task<IBrowserContext> NewRunnerAsync() => site.Browser.NewContextAsync(new()
    {
        ViewportSize = new() { Width = 390, Height = 844 },
        TimezoneId = "Europe/Amsterdam",
        Permissions = ["geolocation"],
        Geolocation = new() { Latitude = 52.0107f, Longitude = 4.2967f, Accuracy = 5 },
    });

    private async Task CreatePlanAsync(string name, string warmUp, string fast, string easy)
    {
        await OpenAsync("schemas/nieuw");
        await _page.GetByLabel("Naam").FillAsync(name);
        await _page.GetByLabel("Warming-up").FillAsync(warmUp);
        await _page.GetByLabel("Cooling-down").FillAsync("");
        await _page.GetByLabel("Aantal herhalingen").FillAsync("1");
        await _page.GetByRole(AriaRole.Group, new() { Name = "Blok 1" }).GetByLabel("Lengte").FillAsync(fast);
        await _page.GetByRole(AriaRole.Group, new() { Name = "Blok 2" }).GetByLabel("Lengte").FillAsync(easy);
        await ClickAsync("Bewaren");
        await Expect(Button("Start")).ToBeVisibleAsync();
    }

    private static async Task<int> SecondsLeftAsync(IPage page) => await page.EvaluateAsync<int>(
        "() => document.querySelector('[aria-label=Intervalschema] .clock').textContent.split(':').reduce((total, part) => total * 60 + Number(part), 0)");

    /// <returns>Wanneer het tweede fluitje begon, op de klok van de computer.</returns>
    private static async Task<double> SecondWhistleAsync(IPage page)
    {
        await page.WaitForFunctionAsync("() => window.whistles.length === 2");
        return await page.EvaluateAsync<double>("performance.timeOrigin + window.whistles[1][1]");
    }

    /// <summary>Het geluid van beide lopers hoort op hetzelfde moment begonnen te zijn.</summary>
    private async Task ExpectSoundTogetherAsync(IPage other)
    {
        const string start = "() => performance.timeOrigin + performance.now() - track.currentTime * 1000";
        double apart = 0;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            apart = await other.EvaluateAsync<double>(start) - await _page.EvaluateAsync<double>(start);
            if (Math.Abs(apart) < MaxApartMilliseconds)
            {
                return;
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }

        Assert.Fail($"Het geluid loopt {apart:0} ms uiteen.");
    }
}
