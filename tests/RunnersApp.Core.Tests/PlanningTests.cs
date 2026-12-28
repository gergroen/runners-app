using System.Xml.Linq;
using RunnersApp.Core.Formatting;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Planning;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Sharing;
using RunnersApp.Core.Tracks;
using RunnersApp.Core.Weather;

namespace RunnersApp.Core.Tests;

public class PlanningTests
{
    private static readonly TrackPoint Amsterdam = new(52.37, 4.89);
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);
    private static readonly PaceGuess Paces = new(TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(5));

    private static readonly IntervalPlan Tempo = new()
    {
        Id = Guid.CreateVersion7(),
        Name = "Tempoblokken",
        WarmUp = TimeSpan.FromMinutes(12),
        Repeats = 4,
        Blocks = [new(BlockKind.Fast, Meters: 1_000), new(BlockKind.Recovery, TimeSpan.FromMinutes(3))],
    };

    // Tijden (UTC) van Open-Meteo, dat ze zelf ook uitrekent; een paar minuten verschil merkt een loper niet.
    [Theory]
    [InlineData(52.37, 4.89, "2026-03-20", "05:43", "17:53")]
    [InlineData(52.37, 4.89, "2026-06-21", "03:18", "20:06")]
    [InlineData(52.37, 4.89, "2025-12-26", "07:50", "15:32")]
    [InlineData(50.85, 5.69, "2026-09-23", "05:25", "17:33")]
    [InlineData(59.9, 10.7, "2026-06-21", "01:54", "20:44")]
    [InlineData(59.9, 10.7, "2025-12-26", "08:20", "14:16")]
    public void Sun_rises_and_sets_on_time(double latitude, double longitude, string day, string rise, string set)
    {
        var noon = DateTimeOffset.Parse($"{day}T12:00Z", System.Globalization.CultureInfo.InvariantCulture);

        var (sunrise, sunset) = Sun.Day(new TrackPoint(latitude, longitude), noon);

        AssertNear(rise, sunrise);
        AssertNear(set, sunset);

        static void AssertNear(string expected, DateTimeOffset? actual) =>
            Assert.InRange((actual!.Value.TimeOfDay - TimeSpan.Parse(expected, System.Globalization.CultureInfo.InvariantCulture)).TotalMinutes, -4, 4);
    }

    [Fact]
    public void Sun_does_not_always_set_in_the_far_north()
    {
        var tromso = new TrackPoint(69.65, 18.96);

        Assert.Equal((null, null), Sun.Day(tromso, new DateTimeOffset(2026, 6, 21, 12, 0, 0, TimeSpan.Zero)));
        Assert.Equal(LightLevel.Day, LightAdvice.For(tromso, Utc(6, 21, 0), Utc(6, 21, 1)).Level);
    }

    [Theory]
    [InlineData(12, 0, 60, LightLevel.Day, "Geen lamp nodig: het blijft licht")]
    [InlineData(15, 20, 60, LightLevel.Day, "Het blijft net licht: de zon gaat onder om 16:3")]
    [InlineData(16, 10, 40, LightLevel.Dusk, "Schemer: een lampje en reflectie")]
    [InlineData(16, 30, 60, LightLevel.Dark, "Donker vanaf 17:1")]
    [InlineData(7, 30, 60, LightLevel.Dark, "Donker tot 08:0")]
    [InlineData(20, 0, 60, LightLevel.Dark, "Donker: hoofdlamp of borstlamp")]
    public void Light_advice_follows_the_sun(int hour, int minute, int minutes, LightLevel level, string summary)
    {
        var start = new DateTimeOffset(2026, 12, 27, hour, minute, 0, Winter);

        var advice = LightAdvice.For(Amsterdam, start, start.AddMinutes(minutes));

        Assert.Equal(level, advice.Level);
        Assert.StartsWith(summary, advice.Summary, StringComparison.Ordinal);
        Assert.Equal("08:50", Dutch.Time(advice.Sunrise!.Value));
    }

    [Fact]
    public void Fog_asks_for_a_light_in_daytime() =>
        Assert.StartsWith("Mist:", LightAdvice.For(Amsterdam, Utc(12, 27, 11), Utc(12, 27, 12), isFoggy: true).Summary, StringComparison.Ordinal);

    [Theory]
    [InlineData(24, 0, 3, "Korte broek, singlet of dun shirt")]
    [InlineData(15, 0, 3, "Korte broek, shirt met korte mouwen")]
    [InlineData(15, 2, 3, "Korte broek, shirt met korte mouwen, waterdicht jack, pet")]
    [InlineData(19, 2, 3, "Korte broek, shirt met korte mouwen, pet")]
    [InlineData(9, 0, 3, "Korte of driekwart broek, shirt met lange mouwen")]
    [InlineData(9, 0, 9, "Korte of driekwart broek, shirt met lange mouwen, winddicht jack")]
    [InlineData(4, 0, 3, "Lange hardloopbroek, shirt met lange mouwen, dunne handschoenen")]
    [InlineData(0, 0, 3, "Lange hardloopbroek, thermoshirt, hardloopjack, handschoenen, muts of hoofdband")]
    [InlineData(-9, 0, 3, "Warme hardloopbroek, thermoshirt, warm shirt, hardloopjack, dikke handschoenen, muts, nekwarmer")]
    public void Clothing_follows_how_cold_it_feels(double feel, double rain, double wind, string expected) =>
        Assert.Equal(expected, ClothingAdvice.For(new RunWeather(feel + 2, feel, new Wind(wind, 0), new Precipitation(rain, 0), 0, false)).Summary);

    [Fact]
    public void Clothing_tips_warn_for_ice_sun_and_heat()
    {
        Assert.Contains(Tips(1, -3, 0, 0), t => t.StartsWith("Het kan glad zijn", StringComparison.Ordinal));
        Assert.Contains(Tips(3, 2, 1, 0), t => t.StartsWith("Het kan glad zijn", StringComparison.Ordinal));
        Assert.DoesNotContain(Tips(8, 6, 0, 0), t => t.StartsWith("Het kan glad zijn", StringComparison.Ordinal));
        Assert.Equal(["Smeer je in: de zonkracht is 6.", "Neem water mee en loop rustiger dan normaal."], Tips(27, 28, 0, 6.2));

        static IReadOnlyList<string> Tips(double temperature, double feel, double snow, double uv) =>
            ClothingAdvice.For(new RunWeather(temperature, feel, new Wind(3, 0), new Precipitation(snow, snow), uv, false)).Tips;
    }

    [Fact]
    public void Duration_comes_from_the_schedule_and_the_rest_of_the_route()
    {
        Assert.Equal(TimeSpan.FromHours(1), PlannedRun.Estimate(null, null, Paces));
        Assert.Equal(TimeSpan.FromMinutes(60), PlannedRun.Estimate(null, 10_000, Paces));

        // 12 minuten inlopen, 4 keer 5 minuten tempo en 4 keer 3 minuten herstel: samen 8 km.
        Assert.Equal(TimeSpan.FromMinutes(44), PlannedRun.Estimate(Tempo, null, Paces));
        Assert.Equal(TimeSpan.FromMinutes(44), PlannedRun.Estimate(Tempo, 5_000, Paces));
        Assert.Equal(TimeSpan.FromMinutes(56), PlannedRun.Estimate(Tempo, 10_000, Paces));
    }

    [Fact]
    public void Forecast_is_read_for_the_time_of_the_run()
    {
        var now = Utc(12, 26, 10);
        var forecast = Read(WeatherFiles.TwoWeeks(now, 8.4, 4.6, new Precipitation(0.6, 0), code: 45));

        var weather = forecast.During(now.AddDays(3), now.AddDays(3).AddMinutes(90))!;
        Assert.Equal((8.4, 4.6, 0.9, true), (Math.Round(weather.Temperature, 6), Math.Round(weather.FeelsLike, 6), Math.Round(weather.Precipitation.WaterMillimeters, 6), weather.IsFoggy));
        Assert.Equal("8 °C, voelt als 5 °C, wind ZW 4 Bft, mist, 0,9 mm regen", weather.Describe());

        // De laatste waarde is van 8 januari om 23:00.
        Assert.NotNull(forecast.During(Utc(1, 8, 22, 2027), Utc(1, 8, 23, 2027)));
        Assert.Null(forecast.During(Utc(1, 8, 22, 2027), Utc(1, 8, 23, 2027).AddMinutes(1)));
        Assert.Equal(new DateOnly(2026, 12, 26), LongForecast.AvailableFrom(Utc(1, 8, 22, 2027)));
        Assert.Equal(new DateOnly(2026, 12, 27), LongForecast.AvailableFrom(Utc(1, 9, 9, 2027)));
    }

    [Fact]
    public void Weather_service_is_not_told_when_the_run_is()
    {
        var url = OpenMeteo.LongUrl(new TrackPoint(52.012345, 4.298765));

        Assert.StartsWith("https://api.open-meteo.com/v1/forecast?latitude=52.01&longitude=4.3&hourly=", url, StringComparison.Ordinal);
        Assert.Contains("&forecast_days=14&", url, StringComparison.Ordinal);
        Assert.DoesNotContain("start", url, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"hourly":{"time":[1798243200],"temperature_2m":[null]}}""")]
    public void Unusable_long_forecasts_are_reported(string json) => Assert.Throws<WeatherException>(() => Read(json));

    [Fact]
    public void Shared_run_tells_everything_the_app_knows()
    {
        var card = ShareCard.ForPlannedRun(Brief(withWeather: true));

        Assert.Equal(["Start", "Route", "Schema", "Weer", "Verlichting", "Kleding"], card.Facts.Select(f => f.Label));
        Assert.Equal(
            """
            Kerstloop (zo 27 dec 2026, 16:45)
            Start: Parkeerplaats Sloterplas
            Route: Rondje, 5,00 km
            Schema: Tempoblokken: warming-up 12:00 · 4 × (tempo 1.000 m, herstel 3:00)
            Weer: 8 °C, voelt als 5 °C, wind ZW 4 Bft, 0,4 mm regen (verwachting van 26 dec, Open-Meteo.com)
            Verlichting: Donker vanaf 17:1
            """.ReplaceLineEndings("\n"),
            card.ToText()[..card.ToText().IndexOf(": hoofdlamp", StringComparison.Ordinal)][..^1]);
        Assert.True(ShareCodec.TryDecode(ShareCodec.Encode(card), out var decoded));
        Assert.True(decoded.IsPlannedRun);
        Assert.Equal(card.ToText(), decoded.ToText());
    }

    [Fact]
    public void Shared_run_leaves_out_what_is_not_known()
    {
        var run = new PlannedRun { Id = Guid.CreateVersion7(), Name = "Avondloop", StartsAt = Utc(12, 27, 19) };

        var card = ShareCard.ForPlannedRun(RunBriefing.Create(run, null, null, null, Paces));

        Assert.Empty(card.Facts);
        Assert.Null(card.Route);
        _ = XElement.Parse(ShareImage.Render(card));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 12)]
    [InlineData(false, 1)]
    public void Poster_keeps_all_text_inside(bool withMap, int longer)
    {
        var briefing = Brief(withWeather: true);
        briefing = briefing with { Run = briefing.Run with { Place = string.Concat(Enumerable.Repeat("Achter de grote parkeerplaats <b> ", longer)) } };
        var card = ShareCard.ForPlannedRun(briefing);
        var tiles = SharePoster.MapOf(TrackCodec.Decode(card.Route!)).Tiles().Select(t => new MapPicture(t, "data:image/png;base64,AAAA")).ToList();

        var svg = XElement.Parse(ShareImage.Render(card, withMap ? tiles : null));

        Assert.Equal(withMap ? tiles.Count : 0, svg.Descendants().Count(e => e.Name.LocalName == "image"));
        var texts = svg.Elements().Where(e => e.Name.LocalName == "text").ToList();
        Assert.All(card.Facts, f => Assert.Contains(texts, t => t.Value == f.Label));
        Assert.All(texts, t => Assert.InRange((int)t.Attribute("y")!, 50, SharePoster.Height - 30));
        Assert.Equal(withMap, texts.Any(t => t.Value.Contains("Kadaster", StringComparison.Ordinal)));

        // De laatste regel van de tekst blijft boven de bronvermelding.
        Assert.True((int)texts[^2].Attribute("y")! < (int)texts[^1].Attribute("y")! - 30);
    }

    [Theory]
    [InlineData("Kerstloop", "Kerstloop")]
    [InlineData("Avondrondje met de club door het bos", "Avondrondje met de club door het bos")]
    [InlineData("Lange duurloop door het hele grote bos met iedereen van de club", "Lange duurloop door het hele grote bos|met iedereen van de club")]
    public void Poster_gives_a_long_name_two_lines(string name, string expected)
    {
        var briefing = Brief(withWeather: false);
        var svg = XElement.Parse(ShareImage.Render(ShareCard.ForPlannedRun(briefing with { Run = briefing.Run with { Name = name } })));

        Assert.Equal(expected, string.Join('|', svg.Elements().Where(e => (string?)e.Attribute("font-weight") == "700").SkipLast(1).Select(e => e.Value)));
    }

    [Theory]
    [InlineData("2026-12-27T19:00", null)]
    [InlineData("2026-12-26T12:00", "Dit moment is al geweest. Kies een moment dat nog komt.")]
    [InlineData("2062-12-27T19:00", "Kijk het jaar na.")]
    [InlineData("", "Vul een datum en een tijd in.")]
    public void Planned_start_has_to_come(string text, string? problem) =>
        Assert.Equal(problem, FieldChecks.PlannedStart(text, new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Unspecified)));

    [Theory]
    [InlineData(25, "geweest")]
    [InlineData(26, "vandaag")]
    [InlineData(27, "morgen")]
    [InlineData(29, "over 3 dagen")]
    public void Days_away_reads_naturally(int day, string expected) =>
        Assert.Equal(expected, Dutch.DaysAway(new DateOnly(2026, 12, day), new DateOnly(2026, 12, 26)));

    [Theory]
    [InlineData("2026-12-23T12:00", "Vanavond 19:00 | Morgenochtend 08:00 | Morgenavond 19:00 | Zondagochtend 10:00")]
    [InlineData("2026-12-23T18:45", "Morgenochtend 08:00 | Morgenavond 19:00 | Zondagochtend 10:00")]
    [InlineData("2026-12-26T12:00", "Vanavond 19:00 | Morgenochtend 08:00 | Morgenavond 19:00")]
    [InlineData("2026-12-27T07:00", "Vanavond 19:00 | Morgenochtend 08:00 | Morgenavond 19:00 | Zondagochtend 10:00")]
    public void Quick_choices_are_still_to_come(string now, string expected) =>
        Assert.Equal(expected, string.Join(" | ", QuickStart.For(DateTime.Parse(now, System.Globalization.CultureInfo.InvariantCulture)).Select(q => $"{q.Label} {q.Time}")));

    [Fact]
    public void Run_belongs_to_the_planned_run_closest_in_time()
    {
        var morning = new PlannedRun { Id = Guid.CreateVersion7(), Name = "Ochtend", StartsAt = Utc(12, 27, 8) };
        var noon = morning with { Id = Guid.CreateVersion7(), Name = "Middag", StartsAt = Utc(12, 27, 13) };

        Assert.Equal("Ochtend", PlannedRun.Match([noon, morning], Utc(12, 27, 10))!.Name);
        Assert.Equal("Middag", PlannedRun.Match([noon, morning], Utc(12, 27, 11))!.Name);
        Assert.Null(PlannedRun.Match([noon, morning], Utc(12, 27, 17)));

        var done = morning with { ActivityId = Guid.CreateVersion7() };
        Assert.True(done.IsPast(Utc(12, 27, 7)));
        Assert.Null(PlannedRun.Match([done], Utc(12, 27, 8)));
    }

    [Fact]
    public void Calendar_file_follows_the_standard()
    {
        var run = new PlannedRun { Id = Guid.Parse("0193e1a0-0000-7000-8000-000000000000"), Name = "Lange duurloop; rustig, met de héle club en iedereen die mee wil lopen", StartsAt = new DateTimeOffset(2026, 12, 27, 10, 0, 0, Winter), Place = "Station" };

        var text = CalendarFile.Write([CalendarEntry.For(run, Tempo, "Rondje", 10_000, Paces)], TimeSpan.FromHours(1), Utc(12, 26, 12));

        var lines = text.Split("\r\n");
        Assert.All(lines, l => Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(l), 0, 75));
        Assert.DoesNotContain("\n", text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
        var unfolded = text.Replace("\r\n ", "", StringComparison.Ordinal);
        Assert.Contains("DTSTART:20261227T090000Z\r\nDTEND:20261227T095600Z\r\n", unfolded, StringComparison.Ordinal);
        Assert.Contains("SUMMARY:Lange duurloop\\; rustig\\, met de héle club en iedereen die mee wil lopen\r\n", unfolded, StringComparison.Ordinal);
        Assert.Contains("LOCATION:Station\r\n", unfolded, StringComparison.Ordinal);
        Assert.Contains("DESCRIPTION:Route: Rondje\\, 10\\,0 km\\nSchema: Tempoblokken\\, warming-up", unfolded, StringComparison.Ordinal);
        Assert.Contains("TRIGGER:-PT60M\r\n", unfolded, StringComparison.Ordinal);
        Assert.EndsWith("END:VEVENT\r\nEND:VCALENDAR\r\n", unfolded, StringComparison.Ordinal);
    }

    [Fact]
    public void Training_plans_are_complete_and_build_up_gently()
    {
        Assert.All(TrainingPlan.All, plan =>
        {
            Assert.All(plan.Weeks, w => Assert.Equal(plan.RunsPerWeek, w.Count));
            Assert.All(plan.Weeks.SelectMany(w => w), r => Assert.True(r.Plan is { IsValid: true } ^ r.Meters is > 0, r.Name));
            Assert.Null(plan.CheckDays([.. TrainingPlan.UsualDays]));
            Assert.Equal("Kies 3 dagen; je hebt er nu 1.", plan.CheckDays([DayOfWeek.Monday]));

            // Geen week vraagt opeens veel meer dan de zwaarste ervoor.
            List<double> minutes = [.. plan.Weeks.Select(w => w.Sum(r => PlannedRun.Estimate(r.Plan, r.Meters, Paces).TotalMinutes))];
            for (var i = 1; i < minutes.Count; i++)
            {
                Assert.InRange(minutes[i] / minutes.Take(i).Max(), 0.5, 1.2);
            }
        });
    }

    [Fact]
    public void Training_plan_is_put_on_the_chosen_days()
    {
        // Zelf gemaakt: de naam van een echte tijdzone verschilt per systeem.
        var summer = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));
        var zone = TimeZoneInfo.CreateCustomTimeZone("nl", Winter, "nl", "nl", "nl", [summer]);
        var plan = TrainingPlan.Find("5km")!;

        // Woensdag 11 maart 2026: dinsdag is al geweest, dus de eerste week begint op maandag 16 maart.
        var runs = plan.Schedule([DayOfWeek.Sunday, DayOfWeek.Tuesday, DayOfWeek.Thursday], new TimeOnly(19, 0), Utc(3, 11, 12), zone);

        Assert.Equal(27, runs.Count);
        Assert.Equal(new DateTimeOffset(2026, 3, 17, 19, 0, 0, Winter), runs[0].StartsAt);
        Assert.Equal([DayOfWeek.Tuesday, DayOfWeek.Thursday, DayOfWeek.Sunday], runs.Take(3).Select(r => r.StartsAt.DayOfWeek));

        // Vanaf 29 maart geldt de zomertijd: het blijft 7 uur 's avonds.
        Assert.Equal(new DateTimeOffset(2026, 3, 31, 19, 0, 0, TimeSpan.FromHours(2)), runs[6].StartsAt);
        Assert.Single(runs.Select(r => r.Training!.Id).Distinct());
        Assert.Equal([1, 1, 1, 2], runs.Take(4).Select(r => r.Training!.Week));
        Assert.All(runs, r => Assert.True(r.IsValid));

        // Op maandag begint hij dezelfde week nog.
        Assert.Equal(new DateOnly(2026, 3, 10), DateOnly.FromDateTime(plan.Schedule([.. TrainingPlan.UsualDays], new TimeOnly(19, 0), Utc(3, 9, 12), zone)[0].StartsAt.DateTime));
    }

    private static RunBriefing Brief(bool withWeather)
    {
        var track = new Track([new(Amsterdam.Latitude, Amsterdam.Longitude), new(Amsterdam.Latitude + (5_000 / 111_195d), Amsterdam.Longitude)]);
        var route = new SavedRoute { Id = Guid.CreateVersion7(), Name = "Rondje", DistanceMeters = 5_000, CreatedAt = TestTracks.Start, HasTrack = true };
        var run = new PlannedRun
        {
            Id = Guid.CreateVersion7(),
            Name = "Kerstloop",
            StartsAt = new DateTimeOffset(2026, 12, 27, 16, 45, 0, Winter),
            RouteId = route.Id,
            PlanId = Tempo.Id,
            Place = "Parkeerplaats Sloterplas",
        };
        var now = Utc(12, 26, 10);
        var forecast = withWeather ? Read(WeatherFiles.TwoWeeks(now, 8.4, 4.6, new Precipitation(0.6, 0))) : null;
        return RunBriefing.Create(run, route, track, Tempo, Paces, forecast, now);
    }

    private static LongForecast Read(string json) => OpenMeteo.ReadLong(WeatherFiles.Bytes(json));

    private static DateTimeOffset Utc(int month, int day, int hour, int year = 2026) => new(year, month, day, hour, 0, 0, TimeSpan.Zero);
}
