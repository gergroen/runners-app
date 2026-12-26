using System.Text.Json;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Sharing;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class GroupRunTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 26, 9, 0, 0, 250, TimeSpan.Zero);

    private static readonly IntervalPlan Plan = new()
    {
        Id = Guid.CreateVersion7(),
        Name = "Zes keer een minuut",
        WarmUp = TimeSpan.FromMinutes(10),
        Repeats = 6,
        Blocks = [new(BlockKind.Fast, TimeSpan.FromMinutes(1), Pace: TimeSpan.FromSeconds(270)), new(BlockKind.Recovery, TimeSpan.FromSeconds(90))],
        CoolDown = TimeSpan.FromMinutes(5),
    };

    private static readonly IntervalPlan ByDistance = Plan with { Blocks = [new(BlockKind.Fast, Meters: 400)] };

    private static readonly Track Route = new(TestTracks.Straight(5_000, 1_500));

    [Fact]
    public void Link_carries_schedule_start_and_whole_route()
    {
        var code = ShareCodec.EncodeGroup(GroupRun.Create(Start.ToOffset(TimeSpan.FromHours(1)), Plan, "Rondje plas", Route));

        Assert.True(code.Length < 2_000, $"Link is {code.Length} tekens.");
        Assert.True(ShareCodec.TryDecodeGroup(code, out var group));
        Assert.Equal(Start, group.StartedAt);
        Assert.Equal((Plan.Name, Plan.Describe(), Guid.Empty), (group.Plan.Name, group.Plan.Describe(), group.Plan.Id));
        Assert.Equal("Rondje plas", group.RouteName);
        var route = TrackCodec.Decode(group.Route!);
        Assert.Equal(Route.DistanceMeters, route.DistanceMeters, 5.0);
        Assert.False(route.HasTime);
    }

    [Fact]
    public void Link_carries_block_groups()
    {
        var plan = Plan with { Repeats = 2, Blocks = [], Groups = [new(3, Plan.Blocks), new(1, [new(BlockKind.Recovery, TimeSpan.FromMinutes(3))])] };

        Assert.True(ShareCodec.TryDecodeGroup(ShareCodec.EncodeGroup(GroupRun.Create(Start, plan, null, null)), out var group));
        Assert.Equal(plan.Steps(), group.Plan.Steps());
        var far = Plan with { Blocks = [], Groups = [new(3, Plan.Blocks), new(1, ByDistance.Blocks)] };
        Assert.False(ShareCodec.TryDecodeGroup(ShareCodec.EncodeGroup(GroupRun.Create(Start, far, null, null)), out _));
    }

    [Fact]
    public void Link_is_found_in_a_message()
    {
        var code = ShareCodec.EncodeGroup(GroupRun.Create(Start, Plan, "Rondje plas", route: null));

        Assert.True(ShareCodec.TryFindGroup($"Kom je ook?\nhttps://voorbeeld.nl/app/meedoen#{code} Tot zo!", out var group));
        Assert.Equal((null, null), (group.RouteName, group.Route));
        Assert.True(ShareCodec.TryFindGroup($"meedoen#{code}", out _));
        Assert.False(ShareCodec.TryFindGroup($"https://voorbeeld.nl/app/delen#{code}", out _));
        Assert.False(ShareCodec.TryFindGroup($"meedoen#{code[..^20]}", out _));
        Assert.False(ShareCodec.TryFindGroup(null, out _));
    }

    [Fact]
    public void Blocks_by_distance_cannot_be_run_as_a_group()
    {
        Assert.True(GroupRun.Supports(Plan));
        Assert.False(GroupRun.Supports(ByDistance));
        Assert.False(ShareCodec.TryDecodeGroup(ShareCodec.EncodeGroup(GroupRun.Create(Start, ByDistance, null, null)), out _));
    }

    [Theory]
    [InlineData("""{"startedAt":"2026-12-26T09:00:00Z"}""")]
    [InlineData("""{"startedAt":"2026-12-26T09:00:00Z","plan":null}""")]
    [InlineData("""{"startedAt":"9999-12-31T23:59:59Z","plan":{"id":"00000000-0000-0000-0000-000000000000","name":"x","repeats":1,"blocks":[{"kind":"Fast","duration":"00:01:00"}]}}""")]
    [InlineData("""{"startedAt":"2026-12-26T09:00:00Z","plan":{"id":"00000000-0000-0000-0000-000000000000","name":"x","repeats":1,"blocks":[null]}}""")]
    [InlineData("""{"startedAt":"2026-12-26T09:00:00Z","plan":{"id":"00000000-0000-0000-0000-000000000000","name":null,"repeats":1,"blocks":[{"kind":"Fast","duration":"00:01:00"}]}}""")]
    [InlineData("""{"startedAt":"2026-12-26T09:00:00Z","route":"kapot","plan":{"id":"00000000-0000-0000-0000-000000000000","name":"x","repeats":1,"blocks":[{"kind":"Fast","duration":"00:01:00"}]}}""")]
    public void Damaged_links_are_refused(string json)
    {
        using var output = new MemoryStream();
        using (var deflate = new System.IO.Compression.DeflateStream(output, System.IO.Compression.CompressionLevel.Fastest))
        {
            deflate.Write(System.Text.Encoding.UTF8.GetBytes(json));
        }

        Assert.False(ShareCodec.TryDecodeGroup(System.Buffers.Text.Base64Url.EncodeToString(output.ToArray()), out _));
    }

    [Fact]
    public void Someone_who_joins_later_changes_blocks_at_the_same_moment()
    {
        var starter = new IntervalProgress(Plan);
        var late = TimeSpan.FromSeconds(700.4);
        starter.Advance(late, 2_000);
        var joiner = IntervalProgress.At(Plan, late, TimeSpan.Zero, 0);

        // 11:40,4: in het eerste herstel, dat tot 12:30 duurt.
        Assert.Equal((BlockKind.Recovery, 1), (joiner.Current!.Block.Kind, joiner.Current.Round));
        Assert.Equal(TimeSpan.FromSeconds(49.6), joiner.TimeLeft(TimeSpan.Zero));
        Assert.Equal(late, joiner.Position(TimeSpan.Zero));
        for (var second = 0; second < 1_200; second++)
        {
            var since = TimeSpan.FromSeconds(second);
            Assert.Equal(starter.Advance(late + since, 0), joiner.Advance(since, 0));
            Assert.Equal(starter.Current, joiner.Current);
        }

        Assert.Null(joiner.Current);
    }

    [Fact]
    public void Pace_in_the_block_counts_from_the_moment_of_joining()
    {
        var joiner = IntervalProgress.At(Plan, TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(100), 400);

        Assert.Equal(TimeSpan.FromMinutes(5), joiner.Pace(TimeSpan.FromSeconds(160), 600)!.Value);
    }

    [Fact]
    public void Joining_after_the_end_finds_a_finished_schedule()
    {
        var group = GroupRun.Create(Start, Plan, null, null);

        Assert.False(group.IsOver(Start + Plan.TotalTime!.Value - TimeSpan.FromSeconds(1)));
        Assert.True(group.IsOver(Start + Plan.TotalTime!.Value));
        Assert.Null(IntervalProgress.At(Plan, TimeSpan.FromDays(400), TimeSpan.Zero, 0).Current);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.05, 0)]
    [InlineData(1.6, 1.6)]
    [InlineData(-0.7, -0.7)]
    [InlineData(40, 40)]
    [InlineData(-3600, -3600)]
    public void Clocks_are_compared_with_a_server_that_only_knows_whole_seconds(double behind, double expected)
    {
        var comparison = new ClockComparison();
        Assert.Equal((false, TimeSpan.Zero), (comparison.IsPrecise, comparison.Behind));

        // Heen 50 en terug 30 milliseconden, met 120 ertussen.
        var questions = 0;
        for (var asked = Start; !comparison.IsPrecise; asked = asked.AddSeconds(0.2), questions++)
        {
            var sent = asked - TimeSpan.FromSeconds(behind);
            comparison.Add(sent, sent.AddSeconds(0.08), DateTimeOffset.FromUnixTimeSeconds(asked.AddSeconds(0.05).ToUnixTimeSeconds()));
        }

        Assert.InRange(questions, 2, 6);
        Assert.Equal(expected, comparison.Behind.TotalSeconds, 0.18);
        Assert.Equal(expected == 0, comparison.Behind == TimeSpan.Zero);
    }

    [Fact]
    public void Slow_connection_does_not_disturb_a_good_clock()
    {
        var comparison = new ClockComparison();
        comparison.Add(Start, Start.AddSeconds(3), DateTimeOffset.FromUnixTimeSeconds(Start.AddSeconds(2.9).ToUnixTimeSeconds()));

        Assert.Equal((false, TimeSpan.Zero), (comparison.IsPrecise, comparison.Behind));
    }

    [Fact]
    public void Start_moves_to_the_clock_of_this_phone_but_never_into_the_future()
    {
        var group = GroupRun.Create(Start, Plan, null, null);

        // Deze klok loopt 40 seconden achter: hier was het toen dus 40 seconden vroeger.
        var now = Start + TimeSpan.FromMinutes(3) - TimeSpan.FromSeconds(40);
        Assert.Equal(TimeSpan.FromMinutes(3), now - group.ToLocalClock(TimeSpan.FromSeconds(40), now).StartedAt);
        Assert.Equal(Start.AddMinutes(-1), group.ToLocalClock(TimeSpan.Zero, Start.AddMinutes(-1)).StartedAt);
    }

    [Fact]
    public void Group_is_kept_in_the_draft_and_older_drafts_still_open()
    {
        var type = RunnersJsonContext.Default.RecordingDraft;
        var group = GroupRun.Create(Start, Plan, "Rondje plas", Route);
        var draft = new RecordingDraft("", TimeSpan.Zero, Start, IntervalProgress.At(Plan, TimeSpan.FromMinutes(3), TimeSpan.Zero, 0).State, Group: group);

        var restored = JsonSerializer.Deserialize(JsonSerializer.Serialize(draft, type), type)!;
        Assert.Equal((group.StartedAt, group.Route), (restored.Group!.StartedAt, restored.Group.Route));
        Assert.Equal(TimeSpan.FromMinutes(-3), restored.Intervals!.StartedAt);
        Assert.Null(JsonSerializer.Deserialize("""{"track":"","active":"00:01:00","savedAt":"2026-12-26T09:00:00Z"}""", type)!.Group);
    }
}
