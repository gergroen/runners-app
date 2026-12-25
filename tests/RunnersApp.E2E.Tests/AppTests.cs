using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;
using static Microsoft.Playwright.Assertions;

namespace RunnersApp.E2E.Tests;

public sealed class AppTests(PublishedSite site) : IAsyncLifetime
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
            Permissions = ["geolocation", "clipboard-read", "clipboard-write"],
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
        _page = await _context.NewPageAsync();
        _page.PageError += (_, error) => AddProblem(error);
        _page.Console += (_, message) =>
        {
            // Een 404-status op een rechtstreeks adres hoort bij GitHub Pages.
            if (message.Type == "error" && !message.Text.Contains("404", StringComparison.Ordinal))
            {
                AddProblem(message.Text);
            }
        };
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        Assert.Empty(_problems);
        Assert.Empty(_foreignRequests);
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

        await _page.ReloadAsync();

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
        await _page.GetByLabel("Route meesturen").CheckAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Link kopiëren" }).ClickAsync();
        await Expect(_page.GetByText("Tekst en link gekopieerd.")).ToBeVisibleAsync();
        var text = await _page.EvaluateAsync<string>("navigator.clipboard.readText()");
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

        var download = await _page.RunAndWaitForDownloadAsync(() =>
            _page.GetByRole(AriaRole.Button, new() { Name = "Afbeelding bewaren" }).ClickAsync());

        Assert.Equal("kerstloop.png", download.SuggestedFilename);
        var bytes = await File.ReadAllBytesAsync((await download.PathAsync())!, TestContext.Current.CancellationToken);
        Assert.Equal("PNG", Encoding.ASCII.GetString(bytes, 1, 3));
        Assert.True(bytes.Length > 10_000);
    }

    [Fact]
    public async Task Route_link_and_gpx_become_an_offline_route()
    {
        await OpenAsync("routes/nieuw");
        await _page.GetByLabel("Plak de link").FillAsync("Kijk: https://www.runnermaps.nl/route/230997");
        await Expect(_page.GetByText("Route 230997 op RunnerMaps herkend.")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Open route op RunnerMaps" }))
            .ToHaveAttributeAsync("href", "https://www.runnermaps.nl/route/230997");
        await _page.GetByLabel("Kies het GPX-bestand").SetInputFilesAsync(GpxFile("Rondje plas", 5_310, withTime: false));
        await Expect(_page.GetByText("5,30 km")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Bewaren" }).ClickAsync();

        await Expect(Heading("Rondje plas")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Open op RunnerMaps" })).ToBeVisibleAsync();
        var download = await _page.RunAndWaitForDownloadAsync(() =>
            _page.GetByRole(AriaRole.Button, new() { Name = "GPX downloaden" }).ClickAsync());
        var gpx = Gpx.Read(await File.ReadAllTextAsync((await download.PathAsync())!, TestContext.Current.CancellationToken));
        Assert.Equal(5_310, gpx.Track.DistanceMeters, 5.0);
    }

    [Fact]
    public async Task Gpx_from_the_phones_share_menu_arrives()
    {
        await OpenAsync();
        await WaitForOfflineAsync();
        await _page.ReloadAsync();
        await Expect(Heading("Deze week")).ToBeVisibleAsync();

        // Bootst na wat Android doet bij delen: een formulier posten naar het share_target.
        await _page.EvaluateAsync(
            """
            gpx => {
              const form = Object.assign(document.createElement('form'), { action: 'ontvangen', method: 'post', enctype: 'multipart/form-data' });
              const input = Object.assign(document.createElement('input'), { type: 'file', name: 'gpx' });
              const data = new DataTransfer();
              data.items.add(new File([gpx], 'route.gpx', { type: 'application/gpx+xml' }));
              input.files = data.files;
              form.append(input);
              document.body.append(form);
              form.submit();
            }
            """,
            Encoding.UTF8.GetString(GpxFile("Gedeelde loop", 5_200).Buffer));

        await Expect(Heading("GPX importeren")).ToBeVisibleAsync();
        await Expect(_page.GetByLabel("Naam")).ToHaveValueAsync("Gedeelde loop");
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
        await _page.GetByRole(AriaRole.Button, new() { Name = "Pauze" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Verder" })).ToBeVisibleAsync();

        await _page.ReloadAsync();

        await Expect(_page.GetByText("Je vorige opname was niet afgerond.")).ToBeVisibleAsync();
        await _page.GetByLabel("Naam").FillAsync("Opgenomen loop");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Afronden en bewaren" }).ClickAsync();
        await Expect(Heading("Opgenomen loop")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Opnemen" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Start" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Backup_restores_everything_after_wiping()
    {
        await OpenAsync();
        await ImportRunAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Instellingen" }).ClickAsync();
        var download = await _page.RunAndWaitForDownloadAsync(() =>
            _page.GetByRole(AriaRole.Button, new() { Name = "Back-up downloaden" }).ClickAsync());
        var file = (await download.PathAsync())!;
        Assert.Single(Backup.Parse(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Activities);

        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Alles wissen" }).ClickAsync();
        await Expect(_page.GetByText("Alles is gewist.")).ToBeVisibleAsync();

        await _page.GetByLabel("Back-up terugzetten").SetInputFilesAsync(file);
        await Expect(_page.GetByText("1 activiteiten en 0 routes teruggezet.")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Activiteiten" }).ClickAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Kerstloop" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Img, new() { Name = "Kaart van Kerstloop" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Unusable_file_gives_a_clear_message()
    {
        await OpenAsync("importeren");
        await _page.GetByLabel("GPX-bestanden").SetInputFilesAsync(new FilePayload
        {
            Name = "foto.gpx",
            MimeType = "application/gpx+xml",
            Buffer = Encoding.UTF8.GetBytes("geen xml"),
        });

        await Expect(_page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("foto.gpx: Dit is geen geldig GPX-bestand.");
    }

    private ILocator Heading(string name) => _page.GetByRole(AriaRole.Heading, new() { Name = name, Level = 1 });

    private async Task OpenAsync(string path = "")
    {
        await _page.GotoAsync(site.Url + path);

        // Start de app niet, dan staat de oorzaak in de console; wacht dan niet de hele tijd uit.
        var started = Expect(_page.GetByRole(AriaRole.Navigation)).ToBeVisibleAsync(new() { Timeout = 30_000 });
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
        await _page.GetByRole(AriaRole.Link, new() { Name = "GPX importeren" }).ClickAsync();
        await _page.GetByLabel("GPX-bestanden").SetInputFilesAsync(GpxFile("Kerstloop", 5_200));
        await _page.GetByRole(AriaRole.Button, new() { Name = "Bewaren" }).ClickAsync();
        await Expect(Heading("Kerstloop")).ToBeVisibleAsync();
    }

    private async Task AddManualRunAsync(string title, string distance, string duration)
    {
        await _page.GetByRole(AriaRole.Link, new() { Name = "Activiteiten" }).ClickAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Zelf invoeren" }).ClickAsync();
        await _page.GetByLabel("Naam").FillAsync(title);
        await _page.GetByLabel("Afstand (km)").FillAsync(distance);
        await _page.GetByLabel("Tijd (u:mm:ss of mm:ss)").FillAsync(duration);
        await _page.GetByRole(AriaRole.Button, new() { Name = "Bewaren" }).ClickAsync();
        await Expect(Heading(title)).ToBeVisibleAsync();
    }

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
