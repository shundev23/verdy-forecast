using VerdyForecast.Application.Common;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Tests.Forecasts;

/// <summary>日程は ScheduleScenario。時計は、次の試合（ID 10）のキックオフの1日前から始まる。</summary>
public class UpdateForecastTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NextVerdyMatch_AddsForecastAndSavesOnce()
    {
        var harness = ScheduleScenario.Create();

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        update.SkipReason.ShouldBeNull();
        var forecast = harness.Forecasts.Items.ShouldHaveSingleItem();
        update.Forecast.ShouldBeSameAs(forecast);
        forecast.MatchId.ShouldBe(ScheduleScenario.NextMatchId);
        forecast.ModelVersionName.ShouldBe(Make.NameOf("v1"));
        forecast.CreatedAt.ShouldBe(harness.Clock.GetUtcNow());
        forecast.HomeRatingBefore.ShouldBeGreaterThan(Elo.InitialRating); // ヴェルディは最初の試合に勝った
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_SameInputsAgain_IsUnchangedWithoutSave()
    {
        var harness = ScheduleScenario.Create();
        var first = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast;
        harness.ResetSaveCount();
        harness.Clock.Advance(TimeSpan.FromHours(1));

        var second = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        second.Outcome.ShouldBe(StageOutcome.Unchanged);
        second.Forecast.ShouldBeSameAs(first);
        harness.Forecasts.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_ResultOfOtherTeamsOnly_IsUnchanged()
    {
        // ヴェルディと相手が出ない試合の結果では、両チームの Elo が変わらないので、予想を足さない
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.SeedMatch(3, new(2026, 11, 29, 5, 0, 0, TimeSpan.Zero), Harness.OtherTeam, ScheduleScenario.Team4, (3, 0));
        harness.ResetSaveCount();

        var result = await harness.UpdateForecast().ExecuteAsync(Ct);

        result.ShouldSucceed().Outcome.ShouldBe(StageOutcome.Unchanged);
        harness.Forecasts.Items.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Execute_OpponentResultAdded_AddsNewForecast()
    {
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.SeedMatch(3, new(2026, 11, 29, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.OtherTeam, (3, 0));
        harness.Clock.Advance(TimeSpan.FromHours(1));
        harness.ResetSaveCount();

        var result = await harness.UpdateForecast().ExecuteAsync(Ct);

        result.ShouldSucceed().Outcome.ShouldBe(StageOutcome.Changed);
        harness.Forecasts.Items.Count.ShouldBe(2);
        harness.Forecasts.Items[1].AwayRatingBefore.ShouldBeGreaterThan(harness.Forecasts.Items[0].AwayRatingBefore); // 相手は勝った
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_HomeEloChangedOnly_AddsNewForecast()
    {
        // ヴェルディ（次の試合のホーム）の前の試合のスコアが訂正されると、ホームの Elo だけが変わる
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.Matches.Items.Single(m => m.Id.Value == 1).RecordResult(Score.Create(3, 0).ShouldSucceed()).ShouldSucceed();

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Forecasts.Items.Count.ShouldBe(2);
        harness.Forecasts.Items[1].HomeRatingBefore.ShouldNotBe(harness.Forecasts.Items[0].HomeRatingBefore);
        harness.Forecasts.Items[1].AwayRatingBefore.ShouldBe(harness.Forecasts.Items[0].AwayRatingBefore);
    }

    [Fact]
    public async Task Execute_HomeEloChangedWithFlatCoefficients_AddsNewForecast()
    {
        // 傾きが 0 の係数では、期待得点は Elo によらず同じ。Elo の変化（ホームだけ）だけで、新しい予想と分かる
        var harness = HarnessWithFlatCoefficients();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.Matches.Items.Single(m => m.Id.Value == 1).RecordResult(Score.Create(3, 0).ShouldSucceed()).ShouldSucceed();

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Forecasts.Items[1].ExpectedGoals.ShouldBe(harness.Forecasts.Items[0].ExpectedGoals);
        harness.Forecasts.Items[1].AwayRatingBefore.ShouldBe(harness.Forecasts.Items[0].AwayRatingBefore);
    }

    [Fact]
    public async Task Execute_AwayEloChangedWithFlatCoefficients_AddsNewForecast()
    {
        var harness = HarnessWithFlatCoefficients();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.SeedMatch(3, new(2026, 11, 29, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.OtherTeam, (3, 0));

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Forecasts.Items[1].ExpectedGoals.ShouldBe(harness.Forecasts.Items[0].ExpectedGoals);
        harness.Forecasts.Items[1].HomeRatingBefore.ShouldBe(harness.Forecasts.Items[0].HomeRatingBefore);
    }

    [Fact]
    public async Task Execute_InputsRevertToEarlierForecast_AddsForecastAgain()
    {
        // スコアの訂正を元に戻すと、材料は最初の予想と同じに戻る。いちばん新しい予想とは違うので、もう一度足す
        // （どれか1つと同じなら足さない、という比べ方だと、古い予想が「いちばん新しい予想」のまま残る）
        var harness = ScheduleScenario.Create();
        var firstMatch = harness.Matches.Items.Single(m => m.Id.Value == 1);
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        firstMatch.RecordResult(Score.Create(3, 0).ShouldSucceed()).ShouldSucceed();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Outcome.ShouldBe(StageOutcome.Changed);
        firstMatch.RecordResult(Score.Create(2, 0).ShouldSucceed()).ShouldSucceed();

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Forecasts.Items.Count.ShouldBe(3);
        harness.Forecasts.Items[2].HomeRatingBefore.ShouldBe(harness.Forecasts.Items[0].HomeRatingBefore);
    }

    [Fact]
    public async Task Execute_NewVersionWithSameValues_AddsForecastWithNewVersion()
    {
        // Elo の設定も係数も同じで、締め切りが新しいバージョン。材料の値は同じでも、バージョンが変われば予想を足す
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v2", ScheduleScenario.SeasonStart.AddDays(1)));

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        update.Forecast!.ModelVersionName.ShouldBe(Make.NameOf("v2"));
        harness.Forecasts.Items.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Execute_SameVersionNameWithChangedCoefficients_AddsNewForecast()
    {
        // 登録したバージョンの値は変えない決まりだが（4-7）、名前を変えずに係数を直しても、期待得点が変わるので気づける
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.ModelVersions.Items.Clear();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf(
            "v1", ScheduleScenario.SeasonStart, coefficients: GoalModelCoefficients.Create(0.35, 0.1, 0.12).ShouldSucceed()));

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Forecasts.Items.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Execute_AfterTwoForecasts_ComparesWithLatest()
    {
        // 予想が2つあるときは、いちばん新しい予想と比べる（最初の予想と比べると、同じ予想が届くたびに増える）
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.SeedMatch(3, new(2026, 11, 29, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.OtherTeam, (3, 0));
        harness.Clock.Advance(TimeSpan.FromHours(1));
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Outcome.ShouldBe(StageOutcome.Changed);
        harness.Clock.Advance(TimeSpan.FromHours(1));

        var third = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        third.Outcome.ShouldBe(StageOutcome.Unchanged);
        third.Forecast.ShouldBeSameAs(harness.Forecasts.Items[1]);
        harness.Forecasts.Items.Count.ShouldBe(2);
    }

    // ---- どの試合の予想を作るか ----

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 11)]
    [InlineData(1, 11)]
    public async Task Execute_AroundKickoffOfNextMatch_ForecastsMatchStillAhead(int secondsFromKickoff, int expectedMatchId)
    {
        // キックオフちょうどの試合は、もう次の試合ではない（予想のロックと同じ境目）
        var harness = ScheduleScenario.Create();
        harness.SetClockToKickoff(secondsFromKickoff);

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        update.Forecast!.MatchId.ShouldBe(new MatchId(expectedMatchId));
    }

    [Fact]
    public async Task Execute_NextMatchPostponed_ForecastsFollowingMatch()
    {
        var harness = ScheduleScenario.Create();
        harness.Matches.Items.Single(m => m.Id == ScheduleScenario.NextMatchId).Postpone().ShouldSucceed();

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Forecast!.MatchId.ShouldBe(ScheduleScenario.FollowingMatchId);
    }

    [Fact]
    public async Task Execute_TwoVerdyMatchesAtSameKickoff_PicksSmallerMatchId()
    {
        // 現実にはないが、決め方を毎回同じにするため、同じ日時なら試合の ID の小さいほうにする（画面 S1 でも同じ決め方を使う）
        var harness = ScheduleScenario.Create();
        var kickoff = Harness.Kickoff.AddHours(-12);
        harness.SeedMatch(13, kickoff, Harness.Verdy, ScheduleScenario.Team4);
        harness.SeedMatch(12, kickoff, Harness.OtherTeam, Harness.Verdy);

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Forecast!.MatchId.ShouldBe(new MatchId(12));
    }

    [Fact]
    public async Task Execute_EarlierMatchWithoutVerdy_IsIgnored()
    {
        var harness = ScheduleScenario.Create();
        harness.SeedMatch(5, Harness.Kickoff.AddHours(-5), Harness.OtherTeam, ScheduleScenario.Team4);

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Forecast!.MatchId.ShouldBe(ScheduleScenario.NextMatchId);
    }

    [Fact]
    public async Task Execute_VersionWithCutoffAfterKickoff_IsNotUsed()
    {
        // 係数の推定の締め切りがキックオフより後のバージョンは、新しくても使わない（データリーケージになる）
        var harness = ScheduleScenario.Create();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v2", Harness.Kickoff.AddSeconds(1)));

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Forecast!.ModelVersionName.ShouldBe(Make.NameOf("v1"));
    }

    // ---- することがない（失敗にしない） ----

    [Fact]
    public async Task Execute_NoMatchesYet_IsSkippedEvenIfVerdyNotRegistered()
    {
        // まだ何も取り込んでいないときは、ヴェルディのチームがなくても、設定の誤りとはみなさない
        var harness = new Harness(registerVerdy: false);
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart));

        await ShouldBeSkippedAsync(harness, ForecastSkipReason.NoUpcomingMatch);
    }

    [Fact]
    public async Task Execute_NoUpcomingVerdyMatch_IsSkipped()
    {
        var harness = ScheduleScenario.Create();
        harness.Clock.SetUtcNow(Harness.Kickoff.AddDays(7)); // 最後の予定の試合（ID 11）のキックオフ

        await ShouldBeSkippedAsync(harness, ForecastSkipReason.NoUpcomingMatch);
    }

    [Fact]
    public async Task Execute_NoModelVersion_IsSkipped()
    {
        var harness = ScheduleScenario.Create();
        harness.ModelVersions.Items.Clear();

        await ShouldBeSkippedAsync(harness, ForecastSkipReason.NoModelVersion);
    }

    [Fact]
    public async Task Execute_OnlyVersionsWithCutoffAfterKickoff_IsSkipped()
    {
        var harness = ScheduleScenario.Create();
        harness.ModelVersions.Items.Clear();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v2", Harness.Kickoff.AddSeconds(1)));

        await ShouldBeSkippedAsync(harness, ForecastSkipReason.NoModelVersion);
    }

    [Fact]
    public async Task Execute_KickoffReachedWhileCreating_AddsNothing()
    {
        // 時計を読むたびに1秒進める。次の試合を選んだのはキックオフの1秒前だが、予想を作ったのはキックオフちょうどになるので、足さない
        var harness = ScheduleScenario.Create();
        harness.SetClockToKickoff(-1);
        harness.Clock.AutoAdvanceAmount = TimeSpan.FromSeconds(1);

        await ShouldBeSkippedAsync(harness, ForecastSkipReason.KickoffReached);
    }

    // ---- Elo の計算を始めたシーズン（慣らしのシーズンの判定。3-2b-3） ----

    [Fact]
    public async Task Execute_OlderSeasonWithResultsImported_AddsForecastWithEarlierStartSeason()
    {
        // 2026-27 しかないときの予想は、Elo を 2026-27 から計算した。2025-26 の結果を取り込むと、材料が変わるので予想を足す
        var harness = ScheduleScenario.Create();
        var first = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        first.EloStartSeason.ShouldBe(Season.Create("2026-27").ShouldSucceed());
        EvaluationScenario.AddPreviousSeason(harness);

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        update.Forecast.ShouldNotBeNull().EloStartSeason.ShouldBe(Season.Create(EvaluationScenario.PreviousSeason).ShouldSucceed());
    }

    [Fact]
    public async Task Execute_OnlyStartSeasonChanged_AddsForecast()
    {
        // 2026-27 にいない2チーム（ID 5 と 6）だけの 2025-26 を、結果つきで取り込んだ。2026-27 のチームは、どれも 1500 から始まるので
        // Elo と期待得点は前の予想と同じだが、Elo の計算を始めたシーズンが変わったので、予想を足す（3-2b-3 で決めたこと）
        var harness = ScheduleScenario.Create();
        var first = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.SeedMatch(101, new DateTimeOffset(2026, 2, 7, 5, 0, 0, TimeSpan.Zero), new(5), new(6), (1, 0), EvaluationScenario.PreviousSeason);

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        var added = update.Forecast.ShouldNotBeNull();
        added.HomeRatingBefore.ShouldBe(first.HomeRatingBefore);
        added.AwayRatingBefore.ShouldBe(first.AwayRatingBefore);
        added.ExpectedGoals.ShouldBe(first.ExpectedGoals);
        update.Outcome.ShouldBe(StageOutcome.Changed);
        added.EloStartSeason.ShouldBe(Season.Create(EvaluationScenario.PreviousSeason).ShouldSucceed());
    }

    [Fact]
    public async Task Execute_OlderSeasonWithOnlyScheduleImported_IsUnchanged()
    {
        // 日程だけの 2025-26 では、Elo も計算を始めたシーズンも変わらないので、予想を足さない
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.SeedMatch(101, new DateTimeOffset(2026, 2, 7, 5, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.Opponent, season: EvaluationScenario.PreviousSeason);

        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Unchanged);
        harness.Forecasts.Items.ShouldHaveSingleItem();
    }

    // ---- 失敗 ----

    [Fact]
    public async Task Execute_VerdyNotRegistered_FailsAndAddsNothing()
    {
        // 試合結果を取り込んだあとにヴェルディのチームが見つからないのは、設定の誤り。失敗にして気づけるようにする
        var harness = new Harness(registerVerdy: false);
        ScheduleScenario.Seed(harness);

        var result = await harness.UpdateForecast().ExecuteAsync(Ct);

        result.ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
        harness.Forecasts.Items.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_DataInWrongOrder_FailsAndAddsNothing()
    {
        var harness = ScheduleScenario.Create();
        ScheduleScenario.AddOutOfOrderPreviousSeason(harness);

        var result = await harness.UpdateForecast().ExecuteAsync(Ct);

        result.ShouldFailWith(RatingErrors.OutOfOrder);
        harness.Forecasts.Items.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(0);
    }

    // ---- 保存しない段階 ----

    [Fact]
    public async Task Stage_AddsForecastWithoutSaving()
    {
        var harness = ScheduleScenario.Create();

        var update = (await harness.UpdateForecast().StageAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Forecasts.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(1);
    }

    [Fact]
    public async Task Stage_TwiceBeforeSaving_SecondSeesUnsavedForecastAndIsUnchanged()
    {
        // 同じユースケースで足した保存前の予想も、検索で返る（3-1 のポートの約束）。二重に足さない
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().StageAsync(Ct)).ShouldSucceed();

        var second = (await harness.UpdateForecast().StageAsync(Ct)).ShouldSucceed();

        second.Outcome.ShouldBe(StageOutcome.Unchanged);
        harness.Forecasts.Items.ShouldHaveSingleItem();
    }

    // バージョン「v1」の係数の傾きを 0 にする（期待得点が Elo によらず同じになる）
    private static Harness HarnessWithFlatCoefficients()
    {
        var harness = ScheduleScenario.Create();
        harness.ModelVersions.Items.Clear();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf(
            "v1", ScheduleScenario.SeasonStart, coefficients: GoalModelCoefficients.Create(0.3, 0.1, 0).ShouldSucceed()));
        return harness;
    }

    private static async Task ShouldBeSkippedAsync(Harness harness, ForecastSkipReason expected)
    {
        var update = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Skipped);
        update.SkipReason.ShouldBe(expected);
        update.Forecast.ShouldBeNull();
        harness.Forecasts.Items.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }
}
