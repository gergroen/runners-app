using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tests;
using RunnersApp.Core.Tracks;
using static Microsoft.Playwright.Assertions;

namespace RunnersApp.E2E.Tests;

public sealed partial class AppTests(PublishedSite site) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly List<string> _problems = [];
    private readonly List<string> _foreignRequests = [];
    private readonly TaskCompletionSource<string> _firstProblem = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IBrowserContext _context = null!;
    private IPage _page = null!;

    public async ValueTask InitializeAsync()
    {
        _context = await site.Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            Locale = "nl-NL",
            TimezoneId = "Europe/Amsterdam",
            Permissions = ["geolocation"],
            Geolocation = new() { Latitude = 52.0107f, Longitude = 4.2967f, Accuracy = 5 },
        });
        _context.Request += (_, request) =>
        {
            // Alles wat het apparaat zou verlaten; blob:, data: en de eigen schermen van de browser niet.
            if (request.Url.StartsWith("http", StringComparison.Ordinal) && !request.Url.StartsWith(site.Url, StringComparison.Ordinal))
            {
                _foreignRequests.Add(request.Url);
            }
        };
        await _context.AddInitScriptAsync("""
            navigator.clipboard.writeText = async text => { window.copied = text; };
            """);
        _page = await _context.NewPageAsync();
        _page.PageError += (_, error) => AddProblem(error);
        _page.Console += (_, message) =>
        {
            // Een 404-status op een rechtstreeks adres hoort bij GitHub Pages.
            if (message.Type == "error" && !message.Text.Contains("404", StringComparison.Ordinal) && !IsExpectedMapError(message))
            {
                AddProblem(message.Text);
            }
        };
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        Assert.True(_problems.Count == 0, string.Join(Environment.NewLine, _problems));
        Assert.DoesNotContain(_foreignRequests, url => !IsAllowedMapRequest(url));
    }

    [Fact]
    public async Task Works_offline_after_the_first_visit()
    {
        await OpenAsync();
        await ImportRunAsync();
        await WaitForOfflineAsync();

        await _context.SetOfflineAsync(true);
        await _page.GotoAsync(site.Url + "statistieken");

        await Expect(Heading("Statistieken")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Jaar" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "5 km" })).ToBeVisibleAsync();

        await AddManualRunAsync("Offline loop", "10,5", "52:30");
        await Expect(_page.GetByText("5:00 /km").First).ToBeVisibleAsync();
        await _context.SetOfflineAsync(false);
    }

    [Fact]
    public async Task Imported_gpx_shows_map_splits_and_record_and_survives_a_reload()
    {
        await OpenAsync();
        await ImportRunAsync();

        await ReloadAsync();

        await Expect(Heading("Kerstloop")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Img, new() { Name = "Kaart van Kerstloop" })).ToBeVisibleAsync();
        await Expect(_page.GetByText("Persoonlijk record op 1 km, 5 km")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "Per kilometer" })).ToBeVisibleAsync();
        await Expect(_page.GetByText("zo 20 dec 2026, 10:00")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Shared_link_opens_for_someone_else_without_storing_anything()
    {
        await OpenAsync();
        await ImportRunAsync();
        await UnfoldAsync("Delen");
        await _page.GetByLabel("Route meesturen").CheckAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Link kopiëren" }).ClickAsync();
        await Expect(_page.GetByText("Tekst en link gekopieerd.")).ToBeVisibleAsync();
        var text = await CopiedAsync();
        var link = Regex.Match(text, @"http\S+").Value;
        Assert.StartsWith(site.Url + "delen#", link, StringComparison.Ordinal);

        await using var other = await site.Browser.NewContextAsync();
        var page = await other.NewPageAsync();
        var response = await page.GotoAsync(link);

        Assert.Equal(200, response!.Status);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Kerstloop" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Img, new() { Name = "Kaart van de route" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Activiteiten" }).ClickAsync();
        await Expect(page.GetByText("Nog geen activiteiten.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Share_image_is_a_real_png()
    {
        await OpenAsync();
        await ImportRunAsync();

        await UnfoldAsync("Delen");
        var download = await _page.RunAndWaitForDownloadAsync(() =>
            _page.GetByRole(AriaRole.Button, new() { Name = "Afbeelding bewaren" }).ClickAsync());

        Assert.Equal("kerstloop.png", download.SuggestedFilename);
        var bytes = await File.ReadAllBytesAsync((await download.PathAsync())!, TestContext.Current.CancellationToken);
        Assert.Equal("PNG", Encoding.ASCII.GetString(bytes, 1, 3));
        Assert.True(bytes.Length > 10_000);
    }

    [Fact]
    public async Task Files_from_the_phones_share_menu_arrive()
    {
        await OpenAsync();
        await WaitForOfflineAsync();
        await ReloadAsync();
        await Expect(Heading("Overzicht")).ToBeVisibleAsync();

        // Bootst na wat Android doet bij delen: een formulier posten naar het share_target.
        await _page.EvaluateAsync(
            """
            ([gpx, fit]) => {
              const form = Object.assign(document.createElement('form'), { action: 'ontvangen', method: 'post', enctype: 'multipart/form-data' });
              const input = Object.assign(document.createElement('input'), { type: 'file', name: 'gpx', multiple: true });
              const data = new DataTransfer();
              data.items.add(new File([gpx], 'route.gpx', { type: 'application/gpx+xml' }));
              data.items.add(new File([Uint8Array.from(atob(fit), c => c.charCodeAt(0))], 'loop.fit', { type: 'application/octet-stream' }));
              input.files = data.files;
              form.append(input);
              document.body.append(form);
              form.submit();
            }
            """,
            new[] { Encoding.UTF8.GetString(GpxFile("Gedeelde loop", 5_200).Buffer), Convert.ToBase64String(WatchFiles.Fit(WatchRun(5_200))) });

        await Expect(Heading("Importeren")).ToBeVisibleAsync();
        await Expect(_page.GetByText("2 gevonden, 0 daarvan staan er al")).ToBeVisibleAsync();
        await Expect(_page.GetByLabel("Naam").First).ToHaveValueAsync("Avondloop");
        await Expect(_page.GetByLabel("Naam").Last).ToHaveValueAsync("Gedeelde loop");
    }

    [Fact]
    public async Task Garmin_zip_with_fit_file_becomes_a_run_with_heart_rate()
    {
        await OpenAsync("importeren");
        await _page.GetByText("Garmin", new() { Exact = true }).ClickAsync();
        await Expect(_page.GetByText("Klik op het tandwiel")).ToBeVisibleAsync();
        await _page.GetByLabel("Bestanden").SetInputFilesAsync(ZipFile("123.zip", WatchFiles.Zip(("123_ACTIVITY.fit", WatchFiles.Fit(WatchRun(5_200))))));
        await Expect(_page.GetByLabel("Naam")).ToHaveValueAsync("Avondloop");
        await ClickAsync("Bewaren");

        await Expect(Heading("Avondloop")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Img, new() { Name = "Kaart van Avondloop" })).ToBeVisibleAsync();
        await Expect(_page.GetByText("151", new() { Exact = true })).ToBeVisibleAsync();
        await UnfoldAsync("Per kilometer");
        await Expect(_page.GetByRole(AriaRole.Cell, new() { Name = "5:00 /km" }).First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Apple_health_export_adds_only_new_runs()
    {
        // Groter dan een stuk van PickedFileStream, zodat het lezen echt in delen gaat.
        var filler = new byte[3 * 1024 * 1024];
        new Random(1).NextBytes(filler);
        var export = WatchFiles.AppleExport(Gpx.Write("Route", new Track(WatchRun(4_700, Start.AddMinutes(2)))), measurements: 200_000, ("apple_health_export/ecg.bin", filler));
        await OpenAsync("importeren");
        await _page.GetByLabel("Bestanden").SetInputFilesAsync(ZipFile("export.zip", export));

        await Expect(_page.GetByText("2 gevonden, 0 daarvan staan er al")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Expect(_page.GetByText("Een training is geen hardlopen en doet niet mee.")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "2 bewaren" }).ClickAsync();
        await Expect(Heading("Activiteiten")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Ochtendloop" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Img, new() { Name = "Kaart van Ochtendloop" })).ToBeVisibleAsync();

        await _page.GetByRole(AriaRole.Link, new() { Name = "Activiteiten" }).ClickAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Importeren" }).ClickAsync();
        await _page.GetByLabel("Bestanden").SetInputFilesAsync(ZipFile("export.zip", export));
        await Expect(_page.GetByText("2 gevonden, 2 daarvan staan er al")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Bewaren" })).ToBeDisabledAsync();
    }

    [Fact]
    public async Task Recording_measures_distance_and_survives_a_crash()
    {
        await OpenAsync("opnemen");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Start" }).ClickAsync();
        for (var i = 1; i <= 5; i++)
        {
            await Task.Delay(1_100, TestContext.Current.CancellationToken);
            await _context.SetGeolocationAsync(new() { Latitude = 52.0107f + (i * 0.00005f), Longitude = 4.2967f, Accuracy = 5 });
        }

        await Expect(_page.GetByText(new Regex(@"^0,0[12] km$"))).ToBeVisibleAsync();
        await HoldPauseAsync();
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Verder" })).ToBeVisibleAsync();

        await ReloadAsync();

        await Expect(_page.GetByText("Je vorige opname was niet afgerond.")).ToBeVisibleAsync();
        await _page.GetByLabel("Naam").FillAsync("Opgenomen loop");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Afronden en bewaren" }).ClickAsync();
        await Expect(Heading("Opgenomen loop")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Opnemen" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Start" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Interval_schedule_whistles_at_every_change_and_survives_a_crash()
    {
        await RecordWhistlesAsync();

        // Een toestel dat het scherm traag loslaat; het bewaren van de stand mag daar niet op wachten.
        await _page.AddInitScriptAsync("""
            const lock = Object.assign(new EventTarget(), { release: () => new Promise(resolve => setTimeout(resolve, 1_000)) });
            Object.defineProperty(navigator, 'wakeLock', { value: { request: async () => lock } });
            """);
        await OpenAsync("opnemen");
        await ClickLinkAsync("Schema kiezen of maken");
        await ClickLinkAsync("Nieuw schema");
        await _page.GetByLabel("Naam").FillAsync("Kort en fel");
        await _page.GetByLabel("Warming-up").FillAsync("");
        await _page.GetByLabel("Cooling-down").FillAsync("");
        await _page.GetByLabel("Aantal herhalingen").FillAsync("1");
        var first = _page.GetByRole(AriaRole.Group, new() { Name = "Blok 1" });
        await first.GetByLabel("Gemeten in").SelectOptionAsync("meters");
        await first.GetByLabel("Lengte").FillAsync("0:05");
        await ClickAsync("Bewaren");
        await Expect(first.GetByText("Vul meters in, van 50 tot 50.000.")).ToBeVisibleAsync();
        await Expect(first.GetByLabel("Lengte")).ToBeFocusedAsync();
        await first.GetByLabel("Gemeten in").SelectOptionAsync("tijd");
        await Expect(first.Locator(".problem:visible")).ToHaveCountAsync(0);
        await first.GetByLabel("Doeltempo").FillAsync("4:30");
        await _page.GetByRole(AriaRole.Group, new() { Name = "Blok 2" }).GetByLabel("Lengte").FillAsync("0:05");
        await SaveAndRunPlanAsync("Kort en fel");

        await Expect(_page.GetByText("tempo 0:05 op 4:30 /km, herstel 0:05 · totaal 0:10")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Start" }).ClickAsync();
        await Expect(Block("Tempo")).ToBeVisibleAsync();
        await Expect(Block("Herstel")).ToBeVisibleAsync(new() { Timeout = 8_000 });
        var whistles = await WhistlesAsync(2);
        Assert.Equal(0.80, whistles[0][0], 0.02);
        Assert.Equal(0.57, whistles[1][0], 0.02);

        // Het eerste fluitje wacht op het geluid van de computer en kan daardoor later zijn; het tweede niet.
        Assert.InRange(whistles[1][1] - whistles[0][1], 4_000, 5_500);
        Assert.NotNull(await _page.EvaluateAsync<string?>("sessionStorage.getItem('gps')"));

        await HoldPauseAsync();
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Verder" })).ToBeVisibleAsync();
        await ReloadAsync();
        await Expect(_page.GetByText("Je vorige opname was niet afgerond.")).ToBeVisibleAsync();
        await Expect(Block("Herstel")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Verder" }).ClickAsync();
        await Expect(Block("Schema klaar")).ToBeVisibleAsync(new() { Timeout = 8_000 });
        Assert.Equal(1.50, (await WhistlesAsync(1))[0][0], 0.02);

        // Na weggooien moet het fluitje het bij een nieuwe start nog steeds doen.
        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await HoldPauseAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Weggooien" }).ClickAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Start" }).ClickAsync();
        await WhistlesAsync(2);
    }

    [Fact]
    public async Task Interval_schedule_runs_without_gps_and_saves_nothing()
    {
        await RecordWhistlesAsync();
        await OpenAsync("schemas/nieuw");
        await _page.GetByLabel("Warming-up").FillAsync("");
        await _page.GetByLabel("Cooling-down").FillAsync("");
        await _page.GetByLabel("Aantal herhalingen").FillAsync("1");
        var first = _page.GetByRole(AriaRole.Group, new() { Name = "Blok 1" });
        await first.GetByLabel("Gemeten in").SelectOptionAsync("meters");
        await first.GetByLabel("Lengte").FillAsync("400");
        await _page.GetByRole(AriaRole.Group, new() { Name = "Blok 2" }).GetByLabel("Lengte").FillAsync("0:05");
        await SaveAndRunPlanAsync();
        await UnfoldAsync("Samen lopen");
        await Expect(_page.GetByText("Samen met een groep kan niet met dit schema")).ToBeVisibleAsync();
        await _page.GetByLabel("Loop ook opnemen").UncheckAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Start" }).ClickAsync();

        await Expect(Heading("Intervalschema")).ToBeVisibleAsync();
        await Expect(Block("Tempo")).ToBeVisibleAsync();
        await Expect(_page.GetByText("400 m", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(_page.GetByText("Afstand", new() { Exact = true })).ToHaveCountAsync(0);
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Groep uitnodigen" })).ToHaveCountAsync(0);
        await _page.GetByRole(AriaRole.Button, new() { Name = "Volgend blok" }).ClickAsync();
        await Expect(Block("Herstel")).ToBeVisibleAsync();
        await WhistlesAsync(2);

        // Ook zonder opname overleeft het schema een herstart.
        await ReloadAsync();
        await Expect(_page.GetByText("Je vorige schema was niet afgerond.")).ToBeVisibleAsync();
        await Expect(_page.GetByLabel("Naam")).ToHaveCountAsync(0);
        await _page.GetByRole(AriaRole.Button, new() { Name = "Verder" }).ClickAsync();
        await Expect(Block("Schema klaar")).ToBeVisibleAsync(new() { Timeout = 8_000 });
        Assert.Equal(1.50, (await WhistlesAsync(1))[0][0], 0.02);

        // Klaar is klaar: ook wie niet op Sluiten tikt, krijgt het schema niet terug.
        await ReloadAsync();
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Start" })).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Activiteiten" }).ClickAsync();
        await Expect(_page.GetByText("Nog geen activiteiten.")).ToBeVisibleAsync();
        Assert.Null(await _page.EvaluateAsync<string?>("sessionStorage.getItem('gps')"));
    }

    [Fact]
    public async Task Block_groups_repeat_on_their_own_and_together_as_a_series()
    {
        var one = _page.GetByRole(AriaRole.Region, new() { Name = "Blokgroep 1" });
        var two = _page.GetByRole(AriaRole.Region, new() { Name = "Blokgroep 2" });
        var series = _page.GetByLabel("Aantal series");
        await OpenAsync("schemas/nieuw");
        await _page.GetByLabel("Warming-up").FillAsync("");
        await _page.GetByLabel("Cooling-down").FillAsync("");
        await _page.GetByLabel("Aantal herhalingen").FillAsync("2");
        await Expect(series).ToHaveCountAsync(0);

        // De nieuwe groep is een kopie: wat daarin verandert, blijft weg uit de eerste.
        await ClickAsync("Blokgroep toevoegen");
        await Expect(two.GetByLabel("Aantal herhalingen")).ToHaveValueAsync("2");
        await two.GetByLabel("Aantal herhalingen").FillAsync("1");
        await two.GetByRole(AriaRole.Button, new() { Name = "Blok 1 verwijderen" }).ClickAsync();
        await two.GetByLabel("Lengte").FillAsync("3:00");
        await Expect(one.GetByLabel("Lengte")).ToHaveCountAsync(2);
        await Expect(one.GetByLabel("Lengte").Nth(1)).ToHaveValueAsync("1:30");

        await series.FillAsync("0");
        await ClickAsync("Bewaren");
        await Expect(_page.Locator(".problem")).ToHaveTextAsync("Vul een getal in van 1 tot en met 99.");
        await Expect(series).ToBeFocusedAsync();
        await series.FillAsync("3");
        await SaveAndRunPlanAsync();
        await Expect(_page.GetByText("3 × (2 × (tempo 1:00, herstel 1:30), herstel 3:00) · totaal 24:00")).ToBeVisibleAsync();

        await _page.GetByLabel("Loop ook opnemen").UncheckAsync();
        await ClickAsync("Start");
        await Expect(_page.GetByText("Serie 1 van 3 · groep 1 van 2 · ronde 1 van 2")).ToBeVisibleAsync();
        for (var i = 0; i < 4; i++)
        {
            await ClickAsync("Volgend blok");
        }

        await Expect(_page.GetByText("Serie 1 van 3 · groep 2 van 2", new() { Exact = true })).ToBeVisibleAsync();
        await ClickAsync("Volgend blok");
        await Expect(_page.GetByText("Serie 2 van 3 · groep 1 van 2 · ronde 1 van 2")).ToBeVisibleAsync();
        await HoldPauseAsync();
        await ClickAsync("Stoppen");

        // Zonder de tweede groep is het weer een gewoon schema.
        await OpenAsync("schemas");
        await OwnPlan("Interval").ClickAsync();
        await Expect(series).ToHaveValueAsync("3");
        await two.GetByRole(AriaRole.Button, new() { Name = "Groep verwijderen" }).ClickAsync();
        await Expect(series).ToHaveCountAsync(0);
        await SaveAndRunPlanAsync();
        await Expect(_page.GetByText("2 × (tempo 1:00, herstel 1:30) · totaal 5:00")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Interval_schedule_plays_as_one_sound_for_a_locked_screen()
    {
        await RecordWhistlesAsync();
        await CaptureTrackAsync(_page);
        await OpenAsync("schemas/nieuw");
        await _page.GetByLabel("Warming-up").FillAsync("0:05");
        await _page.GetByLabel("Cooling-down").FillAsync("");
        await _page.GetByLabel("Aantal herhalingen").FillAsync("1");
        await _page.GetByRole(AriaRole.Group, new() { Name = "Blok 1" }).GetByLabel("Lengte").FillAsync("0:20");
        await _page.GetByRole(AriaRole.Group, new() { Name = "Blok 2" }).GetByLabel("Lengte").FillAsync("0:05");
        await SaveAndRunPlanAsync();
        await Expect(_page.GetByLabel("Ook met scherm op slot")).ToHaveCountAsync(0);
        await _page.GetByLabel("Loop ook opnemen").UncheckAsync();
        await _page.GetByLabel("Ook met scherm op slot").CheckAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Start" }).ClickAsync();
        await _page.WaitForFunctionAsync("() => window.track && !track.paused && track.currentTime > 0.5");

        // Wat de browser echt afspeelt: op welke seconden begint een fluitje?
        var starts = await _page.EvaluateAsync<double[]>("""
            async () => {
              const audio = await new OfflineAudioContext(1, 1, 11025).decodeAudioData(await window.trackBlob.arrayBuffer());
              const starts = [];
              let last = -Infinity;
              audio.getChannelData(0).forEach((value, i) => {
                const second = i / audio.sampleRate;
                if (Math.abs(value) > 0.05) {
                  if (second - last > 2) starts.push(second);
                  last = second;
                }
              });
              return [...starts, audio.duration];
            }
            """);
        double[] expected = [0, 5, 25, 30, 32.5];
        Assert.Equal(expected.Length, starts.Length);
        Assert.All(expected.Zip(starts), pair => Assert.Equal(pair.First, pair.Second, 0.05));

        // Zonder kijken door: het blok wisselt vanzelf, en overslaan laat het geluid meespringen.
        await Expect(Block("Tempo")).ToBeVisibleAsync(new() { Timeout = 8_000 });
        await _page.GetByRole(AriaRole.Button, new() { Name = "Volgend blok" }).ClickAsync();
        await Expect(Block("Herstel")).ToBeVisibleAsync();
        await _page.WaitForFunctionAsync("() => track.currentTime >= 25 && track.currentTime < 28");

        // Pauze op het vergrendelscherm zet ook het schema stil, en verder gaan start het weer.
        await _page.EvaluateAsync("track.pause()");
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Verder" })).ToBeVisibleAsync();
        await _page.EvaluateAsync("track.play()");
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Pauze" })).ToBeVisibleAsync();
        await HoldPauseAsync();
        await _page.WaitForFunctionAsync("() => track.paused");

        await ReloadAsync();
        await Expect(_page.GetByText("Je vorige schema was niet afgerond.")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Verder" }).ClickAsync();
        await _page.WaitForFunctionAsync("() => window.track && !track.paused && track.currentTime > 25");
        await Expect(Block("Schema klaar")).ToBeVisibleAsync(new() { Timeout = 8_000 });

        // Het laatste fluitje klinkt nog uit, daarna is het geluid opgeruimd. Nergens een tweede geluidsbron of GPS.
        await _page.WaitForFunctionAsync("() => !track.hasAttribute('src')");
        Assert.Equal(0, await _page.EvaluateAsync<int>("window.whistles.length"));
        Assert.Null(await _page.EvaluateAsync<string?>("sessionStorage.getItem('gps')"));
        await _page.GetByRole(AriaRole.Button, new() { Name = "Sluiten" }).ClickAsync();
        await Expect(_page.GetByLabel("Loop ook opnemen")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Backup_restores_everything_after_wiping()
    {
        await OpenAsync();
        await ImportRunAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Instellingen" }).ClickAsync();
        await UnfoldAsync("Back-up");
        var download = await _page.RunAndWaitForDownloadAsync(() =>
            _page.GetByRole(AriaRole.Button, new() { Name = "Back-up downloaden" }).ClickAsync());
        var file = (await download.PathAsync())!;
        Assert.Single(Backup.Parse(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Activities);

        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await UnfoldAsync("Alles wissen");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Alles wissen" }).ClickAsync();
        await Expect(_page.GetByText("Alles is gewist.")).ToBeVisibleAsync();

        await _page.GetByLabel("Back-up terugzetten").SetInputFilesAsync(file);
        await Expect(_page.GetByText("1 activiteit, 0 routes en 0 schema's teruggezet.")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Activiteiten" }).ClickAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Kerstloop" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Img, new() { Name = "Kaart van Kerstloop" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Fields_say_what_is_wrong_and_hold_back_saving()
    {
        await OpenAsync("activiteiten/nieuw");
        Assert.SkipUnless(site.HasDateField, "Deze browser heeft geen datumveld.");
        var (start, distance, time) = (_page.GetByLabel("Datum en tijd"), _page.GetByLabel("Afstand (km)"), _page.GetByLabel("Tijd (u:mm:ss of mm:ss)"));
        var problems = _page.Locator(".problem:visible");
        await start.FillAsync("2026-01-02T08:00");
        await ClickAsync("Bewaren");
        await Expect(problems).ToHaveTextAsync(["Vul de afstand in kilometers in, bijvoorbeeld 10,5.", "Vul de tijd in als u:mm:ss of mm:ss, bijvoorbeeld 52:30."]);
        await Expect(distance).ToBeFocusedAsync();
        await Expect(distance).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(distance).ToHaveAccessibleDescriptionAsync("Vul de afstand in kilometers in, bijvoorbeeld 10,5.");

        // Een melding verdwijnt tijdens het typen, zodra het klopt. De rest blijft staan waar het staat.
        var save = _page.GetByRole(AriaRole.Button, new() { Name = "Bewaren" });
        var before = await save.BoundingBoxAsync();
        await distance.PressSequentiallyAsync("15", new() { Delay = 200 });
        await Expect(problems).ToHaveCountAsync(1);
        Assert.Equal(before!.Y, (await save.BoundingBoxAsync())!.Y);
        await time.FillAsync("1:30");
        await Expect(problems).ToHaveTextAsync("Dat is 0:06 /km, en zo snel loopt niemand. Bedoel je 1:30:00?");

        // De tijd hangt van de afstand af, dus die kijkt mee.
        await distance.FillAsync("0,5");
        await distance.BlurAsync();
        await Expect(problems).ToHaveCountAsync(0);
        await distance.FillAsync("15");
        await distance.BlurAsync();
        await Expect(problems).ToHaveCountAsync(1);

        // Op het cijferbord van een telefoon zit geen dubbele punt.
        await time.FillAsync("1.30.00");
        await time.BlurAsync();
        await Expect(problems).ToHaveCountAsync(0);
        await Expect(time).ToHaveValueAsync("1:30:00");

        // Wie de knop rustig indrukt, is langer bezig dan de melding nodig heeft om te verschijnen.
        await start.FillAsync("2150-01-01T10:00");
        await save.ClickAsync(new() { Delay = 400 });
        await Expect(problems).ToHaveTextAsync("Dit moment moet nog komen. Kijk de datum en de tijd na.");
        await Expect(start).ToBeFocusedAsync();
        await start.FillAsync("2026-01-02T10:00");
        await ClickAsync("Bewaren");
        await Expect(Heading("Duurloop")).ToBeVisibleAsync();
        await Expect(_page.GetByText("vr 2 jan 2026, 10:00")).ToBeVisibleAsync();

        // Een weggehaald blok houdt het bewaren niet tegen, en twee schema's heten nooit hetzelfde.
        await OpenAsync("schemas/nieuw");
        await _page.SetViewportSizeAsync(320, 640);
        var height = await PageHeightAsync();
        await _page.GetByRole(AriaRole.Group, new() { Name = "Blok 2" }).GetByLabel("Lengte").FillAsync("kort");
        await ClickAsync("Bewaren");
        await Expect(problems).ToHaveCountAsync(1);

        // Het overzicht geldt niet meer. Werd de pagina daar korter van, dan schoof de volgende knop weg onder de vinger.
        await Expect(_page.GetByText("Je loopt:")).ToBeHiddenAsync();
        Assert.InRange(await PageHeightAsync(), height, int.MaxValue);
        await ClickAsync("Blok 2 verwijderen");
        await ClickAsync("Bewaren");
        await Expect(OwnPlan("Interval")).ToBeVisibleAsync();
        await ClickLinkAsync("Nieuw schema");
        await _page.GetByLabel("Naam").FillAsync("interval");
        await ClickAsync("Bewaren");
        await Expect(problems).ToHaveTextAsync("Je hebt al een schema met deze naam.");
        await _page.GetByLabel("Naam").FillAsync("");
        await ClickAsync("Bewaren");
        await Expect(OwnPlan("Interval 2")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Schedule_form_sums_up_and_asks_before_leaving()
    {
        await OpenAsync("schemas/nieuw");
        await Expect(_page.GetByText("Je loopt: warming-up 10:00 · 6 × (tempo 1:00, herstel 1:30) · cooling-down 5:00 · totaal 30:00")).ToBeVisibleAsync();
        await _page.GetByLabel("Warming-up").FillAsync("8");
        await _page.GetByLabel("Cooling-down").FillAsync("2,30");
        await _page.GetByLabel("Aantal herhalingen").FillAsync("4");
        await _page.GetByLabel("Aantal herhalingen").BlurAsync();
        await Expect(_page.GetByLabel("Warming-up")).ToHaveValueAsync("8:00");
        await Expect(_page.GetByText("Je loopt: warming-up 8:00 · 4 × (tempo 1:00, herstel 1:30) · cooling-down 2:30 · totaal 20:30")).ToBeVisibleAsync();

        // Een tik ernaast, op de balk onderaan, mag het schema niet kosten.
        var questions = new List<string>();
        _page.Dialog += (_, dialog) =>
        {
            questions.Add(dialog.Message);
            _ = questions.Count == 1 ? dialog.DismissAsync() : dialog.AcceptAsync();
        };
        var tab = _page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" }).GetByRole(AriaRole.Link, new() { Name = "Routes" });
        await tab.ClickAsync();
        await Expect(_page.GetByLabel("Warming-up")).ToHaveValueAsync("8:00");
        await tab.ClickAsync();
        await Expect(Heading("Routes")).ToBeVisibleAsync();
        Assert.Equal(["Je schema is nog niet bewaard. Toch weggaan?", "Je schema is nog niet bewaard. Toch weggaan?"], questions);
    }

    [Fact]
    public async Task Unusable_file_gives_a_clear_message()
    {
        await OpenAsync("importeren");
        await _page.GetByLabel("Bestanden").SetInputFilesAsync(new FilePayload
        {
            Name = "foto.gpx",
            MimeType = "application/gpx+xml",
            Buffer = Encoding.UTF8.GetBytes("geen xml"),
        });

        await Expect(_page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("foto.gpx: Dit bestand kan de app niet lezen. Kies een FIT-, GPX-, TCX- of ZIP-bestand.");
    }

    /// <summary>Onthoudt elk geluid dat echt is afgespeeld (lengte in seconden, moment van starten) en telt het gebruik van GPS.</summary>
    private async Task RecordWhistlesAsync(IPage? page = null)
    {
        Assert.SkipUnless(site.HasSound, "Deze browser heeft geen geluid.");
        await (page ?? _page).AddInitScriptAsync("""
        window.whistles = [];
        const start = AudioBufferSourceNode.prototype.start;
        AudioBufferSourceNode.prototype.start = function (...args) {
          const at = performance.now();
          this.addEventListener('ended', () => window.whistles.push([this.buffer.duration, at]));
          return start.apply(this, args);
        };
        const watch = Geolocation.prototype.watchPosition;
        Geolocation.prototype.watchPosition = function (...args) {
          sessionStorage.setItem('gps', 'gebruikt');
          return watch.apply(this, args);
        };
        """);
    }

    /// <summary>Houdt het lange geluid voor een vergrendeld scherm bij, en wat de knoppen daar doen.</summary>
    private async Task CaptureTrackAsync(IPage page)
    {
        Assert.SkipUnless(site.HasLockScreen, "Deze browser heeft geen knoppen op het vergrendelscherm.");
        await page.AddInitScriptAsync("""
        const create = URL.createObjectURL;
        URL.createObjectURL = blob => { window.trackBlob = blob; return create.call(URL, blob); };
        const play = HTMLMediaElement.prototype.play;
        HTMLMediaElement.prototype.play = function () { window.track = this; return play.call(this); };
        window.lockScreen = {};
        const setHandler = MediaSession.prototype.setActionHandler;
        MediaSession.prototype.setActionHandler = function (action, handler) {
          window.lockScreen[action] = handler;
          return setHandler.call(this, action, handler);
        };
        """);
    }

    private ILocator Block(string name, IPage? page = null) => (page ?? _page).GetByRole(AriaRole.Heading, new() { Name = name, Level = 2, Exact = true });

    private async Task<double[][]> WhistlesAsync(int count)
    {
        await _page.WaitForFunctionAsync("count => window.whistles.length >= count", count, new() { Timeout = 5_000 });
        var whistles = await _page.EvaluateAsync<double[][]>("window.whistles");
        Assert.Equal(count, whistles.Length);
        return whistles;
    }

    /// <summary>Opent een blok dat dicht begint.</summary>
    private async Task UnfoldAsync(string title, IPage? page = null)
    {
        var summary = (page ?? _page).Locator("summary").Filter(new() { HasText = title });
        await summary.ClickAsync();
        await Expect(summary.Locator("..")).ToHaveAttributeAsync("open", "");
    }

    /// <summary>Pauze moet je ingedrukt houden, zodat een mouw of een regendruppel de loop niet stilzet.</summary>
    private Task HoldPauseAsync() => _page.GetByRole(AriaRole.Button, new() { Name = "Pauze" }).ClickAsync(new() { Delay = 900 });

    /// <summary>Bewaart een schema en kiest het in de lijst om te lopen.</summary>
    private async Task SaveAndRunPlanAsync(string name = "Interval")
    {
        await ClickAsync("Bewaren");
        await OwnPlan(name).ClickAsync();
        await ClickLinkAsync("Lopen");
        await Expect(Heading("Loop opnemen")).ToBeVisibleAsync();
    }

    /// <summary>Een bewaard schema in de lijst; de voorbeelden eronder kunnen net zo heten.</summary>
    private ILocator OwnPlan(string name) => _page.Locator("section")
        .Filter(new() { Has = _page.GetByRole(AriaRole.Heading, new() { Name = "Jouw schema's" }) })
        .GetByText(name, new() { Exact = true });

    /// <summary>Wat de app naar het klembord stuurde. Het echte is niet in elke browser te lezen.</summary>
    private Task<string> CopiedAsync() => _page.EvaluateAsync<string>("window.copied");

    private ILocator Heading(string name) => _page.GetByRole(AriaRole.Heading, new() { Name = name, Level = 1 });

    private async Task OpenAsync(string path = "")
    {
        await _page.GotoAsync(site.Url + path);
        await WaitForAppAsync();
    }

    private Task<int> PageHeightAsync() => _page.EvaluateAsync<int>("document.documentElement.scrollHeight");

    private async Task ReloadAsync()
    {
        await _page.ReloadAsync();
        await WaitForAppAsync();
    }

    private async Task WaitForAppAsync()
    {
        // Start de app niet, dan staat de oorzaak in de console; wacht dan niet de hele tijd uit.
        var started = Expect(_page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" })).ToBeVisibleAsync(new() { Timeout = 30_000 });
        if (await Task.WhenAny(started, _firstProblem.Task) != started)
        {
            Assert.Fail($"De app start niet: {await _firstProblem.Task}");
        }

        await started;
    }

    private void AddProblem(string problem)
    {
        _problems.Add(problem);
        _firstProblem.TrySetResult(problem);
    }

    private async Task WaitForOfflineAsync() =>
        await _page.EvaluateAsync("navigator.serviceWorker.ready.then(() => true)");

    private async Task ImportRunAsync()
    {
        await _page.GetByRole(AriaRole.Link, new() { Name = "Importeren" }).ClickAsync();
        await _page.GetByLabel("Bestanden").SetInputFilesAsync(GpxFile("Kerstloop", 5_200));
        await ClickAsync("Bewaren");
        await Expect(Heading("Kerstloop")).ToBeVisibleAsync();
    }

    private async Task AddManualRunAsync(string title, string distance, string duration)
    {
        await _page.GetByRole(AriaRole.Link, new() { Name = "Activiteiten" }).ClickAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Zelf invoeren" }).ClickAsync();
        await _page.GetByLabel("Naam").FillAsync(title);
        await _page.GetByLabel("Afstand (km)").FillAsync(distance);
        await _page.GetByLabel("Tijd (u:mm:ss of mm:ss)").FillAsync(duration);
        await ClickAsync("Bewaren");
        await Expect(Heading(title)).ToBeVisibleAsync();
    }

    private static FilePayload ZipFile(string name, byte[] content) => new() { Name = name, MimeType = "application/zip", Buffer = content };

    /// <summary>Zoals een horloge meet: hele seconden, 5:00 per kilometer, om 18:30 Nederlandse tijd.</summary>
    private static List<TrackPoint> WatchRun(double meters, DateTimeOffset? start = null) =>
        [.. Enumerable.Range(0, (int)(meters / 10) + 1).Select(i => new TrackPoint(52 + (i * 10 / 111_195d), 4.3, 2, (start ?? Start.AddHours(8.5)).AddSeconds(i * 3)))];

    /// <summary>Een rondje met vaste straal, elke 10 meter een punt, 5:30 per kilometer.</summary>
    private static FilePayload GpxFile(string name, double meters, bool withTime = true)
    {
        const double Radius = 700;
        var points = Enumerable.Range(0, (int)(meters / 10) + 1).Select(i =>
        {
            var angle = i * 10 / Radius;
            return new TrackPoint(
                52.0107 + (Radius * Math.Sin(angle) / 111_195),
                4.2967 + (Radius * Math.Cos(angle) / (111_195 * Math.Cos(52.0107 * Math.PI / 180))),
                Math.Round(3 + (2 * Math.Sin(angle)), 1),
                withTime ? Start.AddSeconds(i * 3.3) : null);
        });
        return new FilePayload
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"{name}.gpx"),
            MimeType = "application/gpx+xml",
            Buffer = Encoding.UTF8.GetBytes(Gpx.Write(name, new Track(points))),
        };
    }
}
