using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;
using static VerdyForecast.Domain.Tests.TestSupport.ForecastScenario;

namespace VerdyForecast.Domain.Tests.Ratings;

/// <summary>
/// Elo を最初から計算し直す手順（モデルの予想と、レーティングの計算し直しの両方で使う）。
/// 試合は ForecastScenario（2024年: 終わった6試合。2025年: 終わった4試合と、予定の試合）。
/// </summary>
public class EloReplayTests
{
    // どの試合よりも後の時点（終わった試合は、すべて反映する）
    private static readonly DateTimeOffset _afterAll = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // ---- シーズンの順番とチーム ----

    [Fact]
    public void SeasonsOf_OrdersByFirstKickoffAndCollectsTeams()
    {
        var seasons = EloReplay.SeasonsOf(ForecastScenario.Create().History);

        seasons.Select(s => s.Season).ShouldBe([Make.SeasonOf("2024"), Make.SeasonOf("2025")]);
        seasons[0].FirstKickoff.ShouldBe(new DateTimeOffset(2024, 3, 2, 5, 0, 0, TimeSpan.Zero));
        seasons[0].Teams.ShouldBe([Team1, Team2, Team3, Team5], ignoreOrder: true);
        seasons[1].FirstKickoff.ShouldBe(SeasonStart2025);
        seasons[1].Teams.ShouldBe([Team1, Team2, Team3, Team4], ignoreOrder: true);
    }

    [Fact]
    public void SeasonsOf_SameFirstKickoff_OrdersBySeasonName()
    {
        var kickoff = KickoffTime.From(new DateTimeOffset(2027, 2, 1, 5, 0, 0, TimeSpan.Zero));
        Match[] schedule =
        [
            Match.Schedule(Make.SeasonOf("2027"), kickoff, Team1, Team2).ShouldSucceed().WithId(1),
            Match.Schedule(Make.SeasonOf("2026-27"), kickoff, Team3, Team4).ShouldSucceed().WithId(2),
        ];

        EloReplay.SeasonsOf(schedule).Select(s => s.Season).ShouldBe([Make.SeasonOf("2026-27"), Make.SeasonOf("2027")]);
    }

    [Fact]
    public void SeasonsOf_SeasonWithOnlyScheduledMatches_IsIncluded()
    {
        // 日程はシーズンの前に発表されるので、まだ試合のないシーズンも順番に入れる
        Match[] schedule = [Make.ScheduledMatch(Team1, Team2).WithId(1)];

        EloReplay.SeasonsOf(schedule).ShouldHaveSingleItem().Season.ShouldBe(Make.SeasonOf());
    }

    // ---- 計算し直す ----

    [Fact]
    public void Run_UpToLaterSeason_IsSameAsRatingTableByHand()
    {
        var scenario = ForecastScenario.Create();

        var replay = EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed();

        // 手で計算し直す: 2024年の6試合 → 2025年を始める（引き戻しと昇格） → 2025年の終わった4試合
        var table = RatingTable.Create(EloSettings.Default);
        var expected = new List<RatingChange>();
        table.StartSeason(Make.SeasonOf("2024"), [Team1, Team2, Team3, Team5]).ShouldSucceed();
        scenario.History.Take(6).ToList().ForEach(m => expected.Add(table.Apply(m).ShouldSucceed()));
        table.StartSeason(Make.SeasonOf("2025"), [Team1, Team2, Team3, Team4]).ShouldSucceed();
        scenario.History.Skip(6).Take(4).ToList().ForEach(m => expected.Add(table.Apply(m).ShouldSucceed()));
        replay.Changes.ShouldBe(expected);
        replay.Ratings.OrderBy(pair => pair.Key.Value).ShouldBe(table.Ratings.OrderBy(pair => pair.Key.Value));
    }

    [Fact]
    public void Run_UpToEarlierSeason_DoesNotStartLaterSeasons()
    {
        var scenario = ForecastScenario.Create();

        var replay = EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2024"), _afterAll).ShouldSucceed();

        // 2025年を始めていないので、2024年のチーム（降格するチーム5も）のまま
        replay.Ratings.Keys.ShouldBe([Team1, Team2, Team3, Team5], ignoreOrder: true);
        replay.Changes.Select(c => c.MatchId).ShouldBe(scenario.History.Take(6).Select(m => m.Id));
    }

    [Fact]
    public void Run_MatchStartedExactlyAtDataAsOf_IsApplied()
    {
        var scenario = ForecastScenario.Create();
        var lastFinished = scenario.History[9];

        var replay = EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2025"), lastFinished.Kickoff.Utc).ShouldSucceed();

        replay.Changes.Select(c => c.MatchId).ShouldContain(lastFinished.Id);
    }

    [Fact]
    public void Run_MatchStartedOneTickAfterDataAsOf_IsNotApplied()
    {
        var scenario = ForecastScenario.Create();
        var lastFinished = scenario.History[9];

        var replay = EloReplay.Run(
            scenario.History, EloSettings.Default, Make.SeasonOf("2025"), lastFinished.Kickoff.Utc.AddTicks(-1)).ShouldSucceed();

        replay.Changes.Select(c => c.MatchId).ShouldNotContain(lastFinished.Id);
        replay.Changes.Count.ShouldBe(9);
    }

    [Fact]
    public void Run_UnfinishedMatches_AreNotApplied()
    {
        var scenario = ForecastScenario.Create();

        var replay = EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed();

        replay.Changes.Select(c => c.MatchId).ShouldNotContain(scenario.UnfinishedBeforeCutoff.Id);
        replay.Changes.Count.ShouldBe(10);
    }

    [Fact]
    public void Run_SameKickoff_AppliesInMatchIdOrder()
    {
        var later = Make.ScheduledMatch(Team1, Team2).WithId(2);
        var earlier = Make.ScheduledMatch(Team3, Team4).WithId(1);
        later.RecordResult(Make.ScoreOf(1, 0)).ShouldSucceed();
        earlier.RecordResult(Make.ScoreOf(0, 2)).ShouldSucceed();

        var replay = EloReplay.Run([later, earlier], EloSettings.Default, Make.SeasonOf(), Make.KickoffAt().Utc.AddDays(1)).ShouldSucceed();

        replay.Changes.Select(c => c.MatchId.Value).ShouldBe([1, 2]);
    }

    [Fact]
    public void Run_ScheduleInAnyOrder_GivesExactlySameResult()
    {
        var scenario = ForecastScenario.Create();
        Match[] reversed = [.. scenario.History.AsEnumerable().Reverse()];

        var inOrder = EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed();
        var shuffled = EloReplay.Run(reversed, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed();

        shuffled.Changes.ShouldBe(inOrder.Changes);
        shuffled.Ratings.OrderBy(pair => pair.Key.Value).ShouldBe(inOrder.Ratings.OrderBy(pair => pair.Key.Value));
    }

    [Fact]
    public void Run_PreviousSeasonMatchAfterNextSeasonStarted_FailsWithOutOfOrder()
    {
        // 2024年の試合が、2025年の開幕（3月1日）より後にある（日程の誤り）。キックオフの順に計算できないので、失敗を返す
        var scenario = ForecastScenario.Create();
        scenario.AddFinished("2024", new(2025, 3, 5, 5, 0, 0, TimeSpan.Zero), Team1, Team2, 1, 0);

        EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldFailWith(RatingErrors.OutOfOrder);
    }

    [Fact]
    public void Run_SeasonNotInSchedule_Throws() =>
        Should.Throw<ArgumentException>(() =>
            EloReplay.Run(ForecastScenario.Create().History, EloSettings.Default, Make.SeasonOf("2030"), _afterAll))
            .ParamName.ShouldBe("throughSeason");

    // ---- モデルの予想と、計算し直した値がそろう（作業指示書 3-2） ----

    [Theory]
    [InlineData(6)] // 2025年の開幕戦（引き戻した値）
    [InlineData(7)] // 昇格したチーム4の最初の試合（昇格チームの初期値）
    [InlineData(8)]
    [InlineData(9)]
    public void Run_BeforeValues_EqualRatingsTheForecastUsed(int index)
    {
        // その試合の1日前に作った予想と、あとで全部を計算し直したときの「試合前の値」が同じ（同じ手順で計算するため）
        var scenario = ForecastScenario.Create();
        var target = scenario.History[index];
        var forecast = MatchForecaster.Create(target, scenario.History, Model(), new FakeTimeProvider(target.Kickoff.Utc.AddDays(-1))).ShouldSucceed();

        var replay = EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed();

        var change = replay.Changes.Single(c => c.MatchId == target.Id);
        change.Home.Before.ShouldBe(forecast.HomeRatingBefore);
        change.Away.Before.ShouldBe(forecast.AwayRatingBefore);
    }

    [Fact]
    public void Run_TargetFinishedAfterForecast_BeforeValuesEqualForecast()
    {
        // 予想する試合（2025年3月15日）が終わってから計算し直しても、その試合の「試合前の値」は予想に使った値と同じ
        var scenario = ForecastScenario.Create();
        var forecast = MatchForecaster.Create(
            scenario.Target, scenario.History, Model(), new FakeTimeProvider(TargetKickoff.AddDays(-1))).ShouldSucceed();
        scenario.Target.RecordResult(Make.ScoreOf(1, 1)).ShouldSucceed();

        var replay = EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed();

        var change = replay.Changes.Single(c => c.MatchId == scenario.Target.Id);
        change.Home.TeamId.ShouldBe(Team1);
        change.Home.Before.ShouldBe(forecast.HomeRatingBefore);
        change.Away.Before.ShouldBe(forecast.AwayRatingBefore);
    }

    [Fact]
    public void Run_SeasonWithOnlyScheduledMatches_StartsSeasonWithoutChanges()
    {
        // 予定の試合だけのシーズンは、始めるだけで、試合は反映しない（全チーム 1500）
        Match[] schedule = [Make.ScheduledMatch(Team1, Team2).WithId(1)];

        var replay = EloReplay.Run(schedule, EloSettings.Default, Make.SeasonOf(), Make.KickoffAt().Utc.AddDays(1)).ShouldSucceed();

        replay.Changes.ShouldBeEmpty();
        replay.Ratings.Values.ShouldAllBe(rating => rating == Elo.InitialRating);
        replay.Ratings.Keys.ShouldBe(new TeamId[] { Team1, Team2 }, ignoreOrder: true);
    }

    // ---- 実際に計算を始めたシーズン（Elo の慣らしのシーズンの判定。3-2b-3） ----

    [Fact]
    public void Run_OldestSeasonHasResults_StartSeasonIsOldestSeason()
    {
        var replay = EloReplay.Run(ForecastScenario.Create().History, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed();

        replay.StartSeason.ShouldBe(Make.SeasonOf("2024"));
    }

    [Fact]
    public void Run_OldestSeasonHasOnlyScheduledMatches_StartSeasonIsFirstSeasonWithResults()
    {
        // 日程だけの 2023年は、全チームが 1500 のまま引き継がれるので、計算を始めたことにならない
        var scenario = ForecastScenario.Create();
        scenario.AddScheduled("2023", new(2023, 3, 4, 5, 0, 0, TimeSpan.Zero), Team1, Team2);

        var replay = EloReplay.Run(scenario.History, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed();

        replay.StartSeason.ShouldBe(Make.SeasonOf("2024"));
    }

    [Fact]
    public void Run_NoResultApplied_StartSeasonIsThroughSeason()
    {
        // 2024年の試合がどれも材料の時点より後なので、何も反映しない。計算を始めたのは、最後に始めた 2025年
        var replay = EloReplay.Run(
            ForecastScenario.Create().History,
            EloSettings.Default,
            Make.SeasonOf("2025"),
            new DateTimeOffset(2024, 3, 1, 0, 0, 0, TimeSpan.Zero)).ShouldSucceed();

        replay.Changes.ShouldBeEmpty();
        replay.StartSeason.ShouldBe(Make.SeasonOf("2025"));
    }

    [Fact]
    public void Run_OnlyThroughSeasonHasResults_StartSeasonIsThroughSeason()
    {
        // 2025年の試合だけで計算する（2024年がない日程）
        var history = ForecastScenario.Create().History.Where(m => m.Season == Make.SeasonOf("2025")).ToList();

        EloReplay.Run(history, EloSettings.Default, Make.SeasonOf("2025"), _afterAll).ShouldSucceed()
            .StartSeason.ShouldBe(Make.SeasonOf("2025"));
    }
}
