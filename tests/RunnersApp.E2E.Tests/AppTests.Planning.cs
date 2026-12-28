using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RunnersApp.Core.Weather;
using static Microsoft.Playwright.Assertions;

namespace RunnersApp.E2E.Tests;

/// <summary>Een loop plannen, het advies erbij en de afbeelding om anderen uit te nodigen.</summary>
public sealed partial class AppTests
{
    private ILocator Poster => _page.Locator("img.poster");

    [Fact]
    public async Task Planned_run_gives_advice_and_becomes_an_image_to_share()
    {
        Assert.SkipUnless(site.HasDateField, "Deze browser heeft geen datumveld.");
        // Om 1 uur 's nachts is het hier in elk seizoen donker.
        var start = DateTime.UtcNow.Date.AddDays(2).AddHours(1);
        await FakeMapAsync();
        await FakeWeatherAsync(new Precipitation(1.5, 0));
        await OpenAsync("routes/nieuw");
        await ClickAsync("Kaart aanzetten");
        await _page.GetByLabel("Of begin met een GPX-bestand").SetInputFilesAsync(GpxFile("Rondje plas", 5_310, withTime: false));
        await ExpectDrawnAsync(5_310);
        await ClickAsync("Bewaren");
        await ClickLinkAsync("Loop plannen");

        // De route is al gekozen; zonder tijdstip is het nog geen plan.
        await Expect(_page.GetByRole(AriaRole.Combobox, new() { Name = "Route", Exact = true }).Locator("option:checked")).ToHaveTextAsync("Rondje plas (5,3 km)");
        await ClickAsync("Bewaren");
        await Expect(_page.Locator(".problem")).ToHaveTextAsync("Vul een datum en een tijd in.");
        await ClickAsync("Morgenochtend");
        await Expect(_page.GetByLabel("Datum en tijd")).ToHaveValueAsync(new Regex("T08:00$"));
        await _page.GetByLabel("Datum en tijd").FillAsync(start.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture));
        await ClickAsync("Straat bij de start opzoeken");
        await Expect(_page.GetByLabel("Startlocatie")).ToHaveValueAsync("Proefstraat, Testdorp");
        await _page.GetByLabel("Naam").FillAsync("Nachtloop");
        await ClickAsync("Bewaren");

        // De zon rekent de app zelf uit; het weer komt er pas bij als de loper dat wil.
        await Expect(Heading("Nachtloop")).ToBeVisibleAsync();
        await Expect(_page.GetByText("Donker: hoofdlamp of borstlamp, reflectie en een rood lampje achterop.")).ToBeVisibleAsync();
        Assert.DoesNotContain(_foreignRequests, IsWeather);
        await ClickAsync("Weer tonen");
        await Expect(_page.GetByText("Lange hardloopbroek, shirt met lange mouwen, waterdicht jack, dunne handschoenen.")).ToBeVisibleAsync();
        Assert.DoesNotContain("start", Assert.Single(_foreignRequests, IsWeather), StringComparison.Ordinal);

        // De afbeelding is wat je ziet, met de kaart erin.
        await UnfoldAsync("Loop promoten");
        await Expect(Poster).ToHaveAttributeAsync("alt", new Regex("Start: Proefstraat, Testdorp\nRoute: Rondje plas, 5,3. km\nWeer: 8 °C, voelt als 5 °C, wind ZW 4 Bft, .* mm regen .*\nVerlichting: Donker.*\nKleding: Lange"));
        await _page.WaitForFunctionAsync("() => atob(document.querySelector('img.poster').src.split(',')[1]).includes('<image')");
        var download = await _page.RunAndWaitForDownloadAsync(() => ClickAsync("Afbeelding bewaren"));
        Assert.Equal("nachtloop.png", download.SuggestedFilename);
        var bytes = await File.ReadAllBytesAsync((await download.PathAsync())!, TestContext.Current.CancellationToken);
        Assert.Equal("PNG", Encoding.ASCII.GetString(bytes, 1, 3));
        Assert.Equal((1080, 1350), (BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20))));

        await ClickAsync("Link kopiëren");
        await Expect(_page.GetByText("Tekst en link gekopieerd.")).ToBeVisibleAsync();
        var link = Regex.Match(await CopiedAsync(), @"http\S+").Value;
        await using (var other = await site.Browser.NewContextAsync())
        {
            var page = await other.NewPageAsync();
            await page.GotoAsync(link);
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Nachtloop" })).ToBeVisibleAsync();
            await Expect(page.GetByRole(AriaRole.Definition).Filter(new() { HasText = "Lange hardloopbroek" })).ToBeVisibleAsync();
            await Expect(page.GetByRole(AriaRole.Img, new() { Name = "Kaart van de route" })).ToBeVisibleAsync();
        }

        await ClickLinkAsync("Loop starten");
        await Expect(_page.GetByRole(AriaRole.Combobox, new() { Name = "Route volgen" }).Locator("option:checked")).ToHaveTextAsync(new Regex("^Rondje plas"));
        await Expect(_page.GetByRole(AriaRole.Region, new() { Name = "Geplande loop" }).GetByText("Nachtloop")).ToBeVisibleAsync();

        // Ook een geplande loop hoort in de back-up.
        await _page.GetByRole(AriaRole.Link, new() { Name = "Instellingen" }).ClickAsync();
        await UnfoldAsync("Back-up");
        var backup = await _page.RunAndWaitForDownloadAsync(() => ClickAsync("Back-up downloaden"));
        var file = (await backup.PathAsync())!;
        _page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await UnfoldAsync("Alles wissen");
        await ClickAsync("Alles wissen");
        await Expect(_page.GetByText("Alles is gewist.")).ToBeVisibleAsync();
        await _page.GetByLabel("Back-up terugzetten").SetInputFilesAsync(file);
        await Expect(_page.GetByText("0 activiteiten, 1 geplande loop, 1 route en 0 schema's teruggezet.")).ToBeVisibleAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Overzicht" }).ClickAsync();
        await _page.GetByRole(AriaRole.Link, new() { Name = "Nachtloop" }).ClickAsync();
        await Expect(_page.GetByText("Donker: hoofdlamp")).ToBeVisibleAsync();

        await ClickAsync("Verwijderen");
        await Expect(Heading("Overzicht")).ToBeVisibleAsync();
        await Expect(_page.GetByRole(AriaRole.Link, new() { Name = "Nachtloop" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Planned_run_says_which_place_the_weather_is_for()
    {
        await FakeMapAsync();
        await OpenAsync("instellingen");
        await _page.GetByLabel("Kaart gebruiken").CheckAsync();
        await _page.GetByRole(AriaRole.Navigation, new() { Name = "Hoofdmenu" }).GetByRole(AriaRole.Link, new() { Name = "Overzicht" }).ClickAsync();
        await ClickLinkAsync("Loop plannen");
        await ClickAsync("Plek opzoeken");
        await Expect(_page.GetByText("Vul eerst een straat, plaats of adres in.")).ToBeVisibleAsync();
        var place = _page.GetByLabel("Startlocatie");
        await place.FillAsync("Proefstraat");
        await ClickAsync("Plek opzoeken");
        await ClickAsync("Proefstraat, Testdorp");
        await Expect(_page.GetByText("Het weer en het advies zijn voor Proefstraat, Testdorp.")).ToBeVisibleAsync();

        // De tekst is vrij, maar de plek erachter verandert pas na opzoeken.
        await place.FillAsync("Station");
        await place.BlurAsync();
        await Expect(_page.GetByText("zijn nog voor Proefstraat, Testdorp. Start je ergens anders, zoek die plek dan op.")).ToBeVisibleAsync();
        await ClickAsync("Ik start waar ik nu ben");
        await Expect(_page.GetByText("Het weer en het advies zijn voor waar je nu bent.")).ToBeVisibleAsync();
    }
}
