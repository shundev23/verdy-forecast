using VerdyForecast.Application.Common;
using VerdyForecast.Application.Evaluation;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Tests.Evaluation;

/// <summary>
/// 答え合わせの段階（3-2b-3）。日程は EvaluationScenario（2025-26 と 2026-27）か ScheduleScenario（2026-27 だけ）。
/// 終わったヴェルディの試合は、2025-26 の ID 101、104 と、2026-27 の ID 1（予想なし）と、テストの中で試合をする ID 10。
/// </summary>
public class EvaluateMatchesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_FinishedVerdyMatches_StoresRowsAndSavesOnce()
    {
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        harness.ResetSaveCount();

        var update = (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        update.SkipReason.ShouldBeNull();
        update.ReplacedMatches.Select(id => id.Value).ShouldBe([1, 10, 101, 104]);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);

        // ID 10 は5つそろう。ID 1 は予想がないので、ベースラインだけ。2025-26 は前のシーズンがないので、一様だけ
        SubjectsOf(harness, 10).ShouldBe(
        [
            EvaluationSubject.Model,
            EvaluationSubject.MyPredictionBeforeReveal,
            EvaluationSubject.MyPredictionFinal,
            EvaluationSubject.UniformBaseline,
            EvaluationSubject.LeagueFrequencyBaseline,
        ]);
        SubjectsOf(harness, 1).ShouldBe([EvaluationSubject.UniformBaseline, EvaluationSubject.LeagueFrequencyBaseline]);
        SubjectsOf(harness, 101).ShouldBe([EvaluationSubject.UniformBaseline]);
        SubjectsOf(harness, 104).ShouldBe([EvaluationSubject.UniformBaseline]);
    }

    [Fact]
    public async Task Execute_ModelRow_RecordsForecastUsed()
    {
        // キックオフの1時間前に予想を作るので、材料の時点（3時間前）と作った日時が違う（取り違えたら分かるように）
        var harness = EvaluationScenario.Create();
        harness.SetClockToKickoff(-3600);
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);

        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        var forecast = harness.Forecasts.Items.ShouldHaveSingleItem();
        forecast.DataAsOf.ShouldNotBe(forecast.CreatedAt);
        RowOf(harness, 10, EvaluationSubject.Model).Forecast
            .ShouldBe(new UsedForecast(forecast.ModelVersionName, forecast.CreatedAt, forecast.DataAsOf));
        RowOf(harness, 10, EvaluationSubject.UniformBaseline).Forecast.ShouldBeNull();
    }

    [Fact]
    public async Task Execute_NotRevealed_BeforeAndFinalRowsAreSame()
    {
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);

        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        RowOf(harness, 10, EvaluationSubject.MyPredictionBeforeReveal).Evaluation
            .ShouldBe(RowOf(harness, 10, EvaluationSubject.MyPredictionFinal).Evaluation);
    }

    [Fact]
    public async Task Execute_ChangedAfterReveal_BeforeRowUsesSnapshot()
    {
        // 勝ち 2-1 で見せてから、引き分け 1-1 に変えた。結果は 2-1 なので、見る前は的中、最後は外れ
        var harness = EvaluationScenario.Create();
        await SavePredictionAsync(harness, TeamOutcome.Win, 2, 1);
        (await harness.RevealModelForecast().ExecuteAsync(ScheduleScenario.NextMatchId, Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.Clock.Advance(TimeSpan.FromHours(1));
        await SavePredictionAsync(harness, TeamOutcome.Draw, 1, 1);
        EvaluationScenario.FinishNextMatch(harness, 2, 1);

        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        RowOf(harness, 10, EvaluationSubject.MyPredictionBeforeReveal).Evaluation.Outcome.Hit.ShouldBeTrue();
        RowOf(harness, 10, EvaluationSubject.MyPredictionFinal).Evaluation.Outcome.Hit.ShouldBeFalse();
    }

    [Fact]
    public async Task Execute_SameDataAgain_IsUnchangedWithoutSave()
    {
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();
        var replaceCount = harness.Evaluations.ReplaceCount;
        harness.ResetSaveCount();

        var update = (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Unchanged);
        update.ReplacedMatches.ShouldBeEmpty();
        harness.Evaluations.ReplaceCount.ShouldBe(replaceCount);
        harness.Database.SaveCount.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_StoredRowsInOtherOrder_IsUnchanged()
    {
        // 保存した結果の並びの順によらずに、試合と対象の組で比べる
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();
        harness.Evaluations.ListInReverseOrder = true;

        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed().Outcome.ShouldBe(StageOutcome.Unchanged);
    }

    [Fact]
    public async Task Execute_ScoreCorrected_ReplacesOnlyThatMatch()
    {
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();
        EvaluationScenario.NextMatch(harness).RecordResult(Score.Create(0, 0).ShouldSucceed()).ShouldSucceed();

        var update = (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        update.ReplacedMatches.Select(id => id.Value).ShouldBe([10]);
        RowOf(harness, 10, EvaluationSubject.MyPredictionFinal).Evaluation.Outcome.Hit.ShouldBeFalse();
    }

    [Fact]
    public async Task Execute_OlderSeasonImportedLater_UpdatesBaselinesButKeepsModelRow()
    {
        // ヴェルディのいない 2024-25 をあとから取り込んだ。リーグ平均の頻度は変わるが、モデルの行は、保存した予想のまま
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();
        var modelBefore = RowOf(harness, 10, EvaluationSubject.Model);
        var leagueBefore = RowOf(harness, 10, EvaluationSubject.LeagueFrequencyBaseline);
        harness.SeedMatch(201, new DateTimeOffset(2025, 3, 1, 5, 0, 0, TimeSpan.Zero), Harness.OtherTeam, Harness.Opponent, (0, 3), "2024-25");

        var update = (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        update.ReplacedMatches.Select(id => id.Value).ShouldBe([1, 10, 101, 104]);
        RowOf(harness, 10, EvaluationSubject.Model).ShouldBe(modelBefore);
        RowOf(harness, 10, EvaluationSubject.LeagueFrequencyBaseline).ShouldNotBe(leagueBefore);
        SubjectsOf(harness, 101).ShouldBe([EvaluationSubject.UniformBaseline, EvaluationSubject.LeagueFrequencyBaseline]);
    }

    [Fact]
    public async Task Execute_BurnInForecast_HasNoModelRowEvenAfterOlderSeasonImported()
    {
        // 2026-27 しかないときに作った予想は、Elo を 2026-27 から計算したので、慣らしのシーズンの予想。
        // あとで 2025-26 を取り込んでも、保存した予想で判定するので、モデルの行はできない（リーグ平均の頻度はできる）
        var harness = ScheduleScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();
        SubjectsOf(harness, 10).ShouldNotContain(EvaluationSubject.Model);
        EvaluationScenario.AddPreviousSeason(harness);

        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        SubjectsOf(harness, 10).ShouldBe(
        [
            EvaluationSubject.MyPredictionBeforeReveal,
            EvaluationSubject.MyPredictionFinal,
            EvaluationSubject.UniformBaseline,
            EvaluationSubject.LeagueFrequencyBaseline,
        ]);
    }

    [Fact]
    public async Task Execute_KickoffMovedEarlier_ExcludesPredictionAndForecastMadeAfterNewKickoff()
    {
        // 予想とモデルの予想は 12月4日 05:00 に作った。キックオフが 12月4日 04:00 に早まった（取り込みの訂正）
        var harness = EvaluationScenario.Create();
        await SavePredictionAsync(harness, TeamOutcome.Win, 2, 1);
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        var match = EvaluationScenario.NextMatch(harness);
        match.Reschedule(KickoffTime.From(Harness.Kickoff.AddDays(-1).AddHours(-1))).ShouldSucceed();
        match.RecordResult(Score.Create(2, 1).ShouldSucceed()).ShouldSucceed();

        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        SubjectsOf(harness, 10).ShouldBe([EvaluationSubject.UniformBaseline, EvaluationSubject.LeagueFrequencyBaseline]);
    }

    [Fact]
    public async Task Execute_StaleRowsOfMatchNoLongerEvaluated_AreCleared()
    {
        // ヴェルディのチームを取り込み直したなどで、答え合わせの対象でなくなった試合（ID 2: 相手 対 チーム4）の結果が残っていた
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();
        harness.Evaluations.Items.Add(StaleRow(2));
        harness.ResetSaveCount();

        var update = (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        update.ReplacedMatches.Select(id => id.Value).ShouldBe([2]);
        harness.Evaluations.Items.ShouldNotContain(e => e.MatchId == new MatchId(2));
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_OnlyStaleRowsAndNoFinishedVerdyMatch_ClearsThemInsteadOfSkipping()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        harness.Evaluations.Items.Add(StaleRow(99));

        var update = (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Evaluations.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_DoesNotChangePredictionsOrWriteAuditLog()
    {
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        harness.ResetSaveCount();

        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        var prediction = harness.Predictions.Items.Single();
        prediction.ModelRevealedAt.ShouldBeNull();
        prediction.SnapshotAtModelReveal.ShouldBeNull();
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    // ---- することがない、失敗 ----

    [Fact]
    public async Task Execute_NoMatchesYet_IsSkipped()
    {
        var harness = new Harness(registerVerdy: false);

        var update = (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Skipped);
        update.SkipReason.ShouldBe(EvaluationSkipReason.NoMatches);
    }

    [Fact]
    public async Task Execute_NoFinishedVerdyMatchAndNothingStored_IsSkipped()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var update = (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Skipped);
        update.SkipReason.ShouldBe(EvaluationSkipReason.NothingToEvaluate);
        harness.Database.SaveCount.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_VerdyNotRegisteredWithMatches_Fails()
    {
        var harness = new Harness(registerVerdy: false);
        ScheduleScenario.Seed(harness);

        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);

        harness.Evaluations.Items.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(0);
    }

    // ---- 保存しない段階（3-2c で、処理済みの記録と1回で保存する） ----

    [Fact]
    public async Task Stage_ReplacesWithoutSaving()
    {
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        harness.ResetSaveCount();

        var update = (await harness.EvaluateMatches().StageAsync(Ct)).ShouldSucceed();

        update.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(update.ReplacedMatches.Count);
    }

    // ---- テスト用の補助 ----

    private static async Task SavePredictionAsync(Harness harness, TeamOutcome choice, int verdyGoals, int opponentGoals)
    {
        var command = new SaveMyPredictionCommand(ScheduleScenario.NextMatchId, choice, verdyGoals, opponentGoals, null, null, null);
        (await harness.SaveMyPrediction().ExecuteAsync(command, Ct)).ShouldSucceed();
    }

    private static List<EvaluationSubject> SubjectsOf(Harness harness, int matchId) =>
        [.. harness.Evaluations.Items.Where(e => e.MatchId == new MatchId(matchId)).Select(e => e.Subject).Order()];

    private static MatchEvaluation RowOf(Harness harness, int matchId, EvaluationSubject subject) =>
        harness.Evaluations.Items.Single(e => e.MatchId == new MatchId(matchId) && e.Subject == subject);

    private static MatchEvaluation StaleRow(int matchId) =>
        new(
            new MatchId(matchId),
            EvaluationSubject.UniformBaseline,
            new PredictionEvaluation(new ForecastScores(0.2, 0.4, 1.1, Hit: true), Score: null),
            Forecast: null);
}
