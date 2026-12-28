using RunnersApp.Core.Formatting;

namespace RunnersApp.Core.Tests;

public class FieldChecksTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 14, 30, 0, DateTimeKind.Unspecified);

    [Theory]
    [InlineData("2026-12-26T14:30", null)]
    [InlineData("2026-12-26T14:29:59", null)]
    [InlineData("1950-01-01T00:00", null)]
    [InlineData("2026-12-26T14:31", "Dit moment moet nog komen")]
    [InlineData("0206-12-26T10:00", "Kijk het jaar na")]
    [InlineData("", "Vul een datum en een tijd in")]
    [InlineData(null, "Vul een datum en een tijd in")]
    [InlineData("gisteren", "Vul een datum en een tijd in")]
    public void Start_is_a_moment_that_has_been(string? text, string? problem) => Expect(problem, FieldChecks.Start(text, Now));

    [Theory]
    [InlineData("2026-12-26T13:30", "1:00:00", null)]
    [InlineData("2026-12-26T13:30", "1:00:01", "Een loop van 1:00:01 die toen begon, is nog niet klaar")]
    [InlineData("2026-12-26T14:29", "", null)]
    [InlineData("2026-12-26T14:29", "lang", null)]
    [InlineData("2026-12-26T14:31", "0:10", "Dit moment moet nog komen")]
    public void Entered_run_is_already_over(string start, string duration, string? problem) => Expect(problem, FieldChecks.Start(start, duration, Now));

    [Theory]
    [InlineData("Rondje plas", null)]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    [InlineData(" rondje BOS ", "bezet")]
    public void Name_is_still_free(string? name, string? problem) =>
        Expect(problem, FieldChecks.Name(name, new HashSet<string>(["Rondje bos"], StringComparer.OrdinalIgnoreCase), "bezet"));

    [Theory]
    [InlineData("10,5", null)]
    [InlineData("0,1", null)]
    [InlineData("1000", null)]
    [InlineData("5000", "niet in meters")]
    [InlineData("0", "Vul de afstand in kilometers in")]
    [InlineData("0,0004", "Vul de afstand in kilometers in")]
    [InlineData("-5", "Vul de afstand in kilometers in")]
    [InlineData("10 km", "Vul de afstand in kilometers in")]
    [InlineData("", "Vul de afstand in kilometers in")]
    [InlineData(null, "Vul de afstand in kilometers in")]
    public void Distance_is_in_kilometers(string? text, string? problem) => Expect(problem, FieldChecks.Distance(text));

    [Theory]
    [InlineData("52:30", "10,5", null)]
    [InlineData("0:12", "0,1", null)]
    [InlineData("9:00:00", "10", null)]
    [InlineData("1:30", "15", "Bedoel je 1:30:00?")]
    [InlineData("5:00", "4", "Kijk de tijd en de afstand na")]
    [InlineData("0:20:00", "42", "Kijk de tijd en de afstand na")]
    [InlineData("10:00:00", "10", "meer dan een uur per kilometer")]
    [InlineData("52.30", "10,5", "Vul de tijd in als")]
    [InlineData("0:00", "10,5", "Vul de tijd in als")]
    [InlineData(null, null, "Vul de tijd in als")]
    public void Run_time_fits_the_distance(string? time, string? kilometers, string? problem) => Expect(problem, FieldChecks.RunTime(time, kilometers));

    [Fact]
    public void Run_time_does_not_complain_about_a_wrong_distance() => Assert.Null(FieldChecks.RunTime("1:30", "ver"));

    [Theory]
    [InlineData("", null)]
    [InlineData("4:30", null)]
    [InlineData("1:59", "van 2:00 tot 20:00")]
    [InlineData("hard", "van 2:00 tot 20:00")]
    public void Pace_may_be_empty(string text, string? problem) => Expect(problem, FieldChecks.Pace(text));

    [Theory]
    [InlineData("1", null)]
    [InlineData(" 99 ", null)]
    [InlineData("0", "van 1 tot en met 99")]
    [InlineData("100", "van 1 tot en met 99")]
    [InlineData("2,5", "van 1 tot en met 99")]
    [InlineData("", "van 1 tot en met 99")]
    public void Repeats_are_a_whole_number(string text, string? problem) => Expect(problem, FieldChecks.Repeats(text));

    [Theory]
    [InlineData("3", 9, null)]
    [InlineData("0", 9, "van 1 tot en met 99")]
    [InlineData("10", 200, null)]
    [InlineData("11", 200, "Samen zijn dit 2.200 blokken")]
    public void Series_and_groups_together_stay_within_reason(string text, int steps, string? problem) => Expect(problem, FieldChecks.Series(text, steps));

    [Theory]
    [InlineData("0:05", null)]
    [InlineData("5:00:00", null)]
    [InlineData("0:04", "minstens 5 seconden")]
    [InlineData("5:00:01", "hoogstens 5 uur")]
    [InlineData("", "Vul een tijd in")]
    [InlineData("400 m", "Vul een tijd in")]
    public void Block_time_has_limits(string text, string? problem) => Expect(problem, FieldChecks.BlockTime(text));

    [Fact]
    public void Warm_up_may_be_left_out()
    {
        Assert.Null(FieldChecks.OptionalBlockTime(" "));
        Assert.NotNull(FieldChecks.OptionalBlockTime("0:01"));
    }

    [Theory]
    [InlineData("50", null)]
    [InlineData("400", null)]
    [InlineData("50000", null)]
    [InlineData("49", "van 50 tot 50.000")]
    [InlineData("50001", "van 50 tot 50.000")]
    [InlineData("1:00", "van 50 tot 50.000")]
    public void Block_meters_have_limits(string text, string? problem) => Expect(problem, FieldChecks.BlockMeters(text));

    [Theory]
    [InlineData("20", null)]
    [InlineData("0,5", "van 1 tot 300")]
    [InlineData("301", "van 1 tot 300")]
    [InlineData("veel", "van 1 tot 300")]
    [InlineData("", "van 1 tot 300")]
    public void Kilometers_have_limits(string text, string? problem) => Expect(problem, FieldChecks.Kilometers(text, 1_000, 300_000));

    [Theory]
    [InlineData("19:00", true)]
    [InlineData("07:30:00", true)]
    [InlineData("25:00", false)]
    [InlineData("", false)]
    public void Time_of_day(string text, bool isTime) => Assert.Equal(isTime, FieldChecks.TryParseTime(text, out _));

    [Fact]
    public void Empty_goal_is_allowed() => Assert.Null(FieldChecks.Kilometers(" ", 1_000, 300_000, mayBeEmpty: true));

    [Fact]
    public void Counts_in_words()
    {
        Assert.Equal("1 route", Dutch.Count(1, "route", "routes"));
        Assert.Equal("0 routes", Dutch.Count(0, "route", "routes"));
        Assert.Equal("1.200 routes", Dutch.Count(1_200, "route", "routes"));
    }

    private static void Expect(string? problem, string? actual)
    {
        if (problem is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.Contains(problem, actual, StringComparison.Ordinal);
        }
    }
}
