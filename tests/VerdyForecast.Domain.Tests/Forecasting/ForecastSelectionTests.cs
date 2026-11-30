using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Forecasting;

/// <summary>
/// 画面に見せる予想と、答え合わせに使う予想の選び方（作った日時が今のキックオフより前で、いちばん新しいもの）。
/// </summary>
public class ForecastSelectionTests
{
    private const int MatchIdValue = 10;
    private static readonly TeamId _verdy = new(1);
    private static readonly TeamId _opponent = new(2);

    [Fact]
    public void LatestBefore_PicksNewestCreatedBeforeKickoff_InAnyOrder()
    {
        var match = Target();
        var oldest = ForecastAt(match, hoursFromKickoff: -72);
        var newest = ForecastAt(match, hoursFromKickoff: -1);
        var middle = ForecastAt(match, hoursFromKickoff: -24);

        Forecast.LatestBefore(match, [oldest, newest, middle]).ShouldBeSameAs(newest);
        Forecast.LatestBefore(match, [newest, middle, oldest]).ShouldBeSameAs(newest);
    }

    [Fact]
    public void LatestBefore_CreatedAtKickoff_IsNotUsed()
    {
        var match = Target();
        var before = ForecastAt(match, hoursFromKickoff: -1);
        var atKickoff = ForecastAt(match, match.Kickoff.Utc);

        Forecast.LatestBefore(match, [before, atKickoff]).ShouldBeSameAs(before);
    }

    [Fact]
    public void LatestBefore_CreatedOneTickBeforeKickoff_IsUsed()
    {
        // どちらも材料の時点はキックオフの3時間前で同じ。作った日時で選ぶので、並びの順によらない
        var match = Target();
        var earlier = ForecastAt(match, hoursFromKickoff: -1);
        var justBefore = ForecastAt(match, match.Kickoff.Utc.AddTicks(-1));

        Forecast.LatestBefore(match, [earlier, justBefore]).ShouldBeSameAs(justBefore);
        Forecast.LatestBefore(match, [justBefore, earlier]).ShouldBeSameAs(justBefore);
    }

    [Fact]
    public void LatestBefore_KickoffMovedEarlier_ComparesWithCurrentKickoff()
    {
        // 取り込みでキックオフが1日早まった。早まる前に、新しいキックオフより後に作った予想は使わない
        var match = Target();
        var twoDaysBefore = ForecastAt(match, hoursFromKickoff: -48);
        var oneHourBefore = ForecastAt(match, hoursFromKickoff: -1);
        match.Reschedule(KickoffTime.From(match.Kickoff.Utc.AddDays(-1))).ShouldSucceed();

        Forecast.LatestBefore(match, [twoDaysBefore, oneHourBefore]).ShouldBeSameAs(twoDaysBefore);
    }

    [Fact]
    public void LatestBefore_KickoffMovedEarlierByLessThanThreeHours_ComparesCreationTimeNotDataTime()
    {
        // キックオフの1時間前に作った予想（材料の時点は3時間前）。そのあと、キックオフが2時間早まった。
        // 材料の時点は新しいキックオフより前だが、作ったのは新しいキックオフのあとなので使わない
        var match = Target();
        var fiveHoursBefore = ForecastAt(match, hoursFromKickoff: -5);
        var oneHourBefore = ForecastAt(match, hoursFromKickoff: -1);
        match.Reschedule(KickoffTime.From(match.Kickoff.Utc.AddHours(-2))).ShouldSucceed();

        Forecast.LatestBefore(match, [fiveHoursBefore, oneHourBefore]).ShouldBeSameAs(fiveHoursBefore);
    }

    [Fact]
    public void LatestBefore_SameCreatedAt_PicksLaterInList()
    {
        // 一覧は、同じ日時なら足した順（IForecastRepository）なので、あとのものが新しい
        var match = Target();
        var first = ForecastAt(match, hoursFromKickoff: -1, version: "v1");
        var second = ForecastAt(match, hoursFromKickoff: -1, version: "v2");

        Forecast.LatestBefore(match, [first, second]).ShouldBeSameAs(second);
        Forecast.LatestBefore(match, [second, first]).ShouldBeSameAs(first);
    }

    [Fact]
    public void LatestBefore_OnlyCreatedAfterKickoff_ReturnsNull()
    {
        var match = Target();

        Forecast.LatestBefore(match, [ForecastAt(match, hoursFromKickoff: 1)]).ShouldBeNull();
    }

    [Fact]
    public void LatestBefore_NoForecasts_ReturnsNull() =>
        Forecast.LatestBefore(Target(), []).ShouldBeNull();

    [Theory]
    [InlineData(-1)] // 選ばれるはずの予想
    [InlineData(-3)] // 古いので選ばれない予想
    [InlineData(1)] // キックオフのあとなので選ばれない予想
    public void LatestBefore_ForecastOfAnotherMatch_ThrowsEvenIfNotSelected(int otherHoursFromKickoff)
    {
        // 選ぶかどうかにかかわらず、ほかの試合の予想が混ざっていたら、プログラムの誤りとして止める
        var match = Target();
        var other = Make.ScheduledMatch(_verdy, _opponent).WithId(MatchIdValue + 1);
        Forecast[] forecasts = [ForecastAt(match, hoursFromKickoff: -2), ForecastAt(other, otherHoursFromKickoff)];

        Should.Throw<ArgumentException>(() => Forecast.LatestBefore(match, forecasts)).ParamName.ShouldBe("forecasts");
    }

    // 試合の状態を変えるテストがあるので、テストごとに新しい試合を作る
    private static Match Target() => Make.ScheduledMatch(_verdy, _opponent).WithId(MatchIdValue);

    private static Forecast ForecastAt(Match match, int hoursFromKickoff, string version = "v1") =>
        ForecastAt(match, match.Kickoff.Utc.AddHours(hoursFromKickoff), version);

    // 選び方は作った日時で決まる。材料の時点は MatchForecaster と同じく、作った日時と（作ったときの）キックオフの3時間前の早いほう
    // （作った日時と材料の時点が違う予想でも、作った日時で選んでいることが分かるように）。中身は作り物の固定値
    private static Forecast ForecastAt(Match match, DateTimeOffset createdAt, string version = "v1")
    {
        var latestUsable = match.Kickoff.Utc - MatchForecaster.ResultAvailableAfter;
        var expectedGoals = ExpectedGoals.Create(1.4, 1.1).ShouldSucceed();
        return new Forecast(
            match.Id,
            Make.NameOf(version),
            createdAt,
            createdAt < latestUsable ? createdAt : latestUsable,
            homeRatingBefore: 1500,
            awayRatingBefore: 1500,
            expectedGoals,
            ScoreDistribution.FromExpectedGoals(expectedGoals),
            Make.SeasonOf("2025-26"));
    }
}
