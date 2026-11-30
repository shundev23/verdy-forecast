using VerdyForecast.Application.Common;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Evaluation;

namespace VerdyForecast.Application.Tests.Evaluation;

/// <summary>画面 S4 の成績のまとめ（3-2b-3）。日程は EvaluationScenario（2025-26 と 2026-27）。</summary>
public class GetEvaluationSummaryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_AfterEvaluation_ReturnsSeasonsWithCountsAndPairedSummary()
    {
        // 2025-26 は終わった試合が2つで、比べられる試合はない（どちらもモデルの予想も自分の予想もなく、前のシーズンがないのでリーグ平均の頻度も出ない）。
        // 2026-27 は終わった試合が2つで、比べたのは ID 10 だけ
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        var report = (await harness.GetEvaluationSummary().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        report.Seasons.Select(s => (s.Season.Value, s.FinishedMatchCount, s.PairedMatchCount)).ShouldBe(
        [
            (EvaluationScenario.PreviousSeason, 2, 0),
            ("2026-27", 2, 1),
        ]);
        var overall = report.Overall.ShouldNotBeNull();
        overall.MatchCount.ShouldBe(1);
        overall.Model.ShouldBe(EvaluationSummary.From([Row(harness, EvaluationSubject.Model).Evaluation]).ShouldSucceed());
        overall.MyPredictionFinal.Hits.ShouldBe(1);
        overall.UniformBaseline.MeanRps.ShouldBe(Row(harness, EvaluationSubject.UniformBaseline).Evaluation.Outcome.Rps);
    }

    [Fact]
    public async Task Execute_FinishedMatchesButNothingPaired_ReturnsSeasonsWithoutSummaries()
    {
        // 答え合わせはしたが、比べられる試合がない（「まだない」）。シーズンと試合の数は出す
        var harness = EvaluationScenario.Create();
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();

        var report = (await harness.GetEvaluationSummary().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        report.Overall.ShouldBeNull();
        report.Seasons.Select(s => s.FinishedMatchCount).ShouldBe([2, 1]);
        report.Seasons.ShouldAllBe(s => s.Paired == null);
    }

    [Fact]
    public async Task Execute_WritesNothing()
    {
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();
        harness.ResetSaveCount();

        (await harness.GetEvaluationSummary().ExecuteAsync(Ct)).ShouldSucceed();

        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_NoMatchesYet_ReturnsNull()
    {
        var harness = new Harness(registerVerdy: false);

        (await harness.GetEvaluationSummary().ExecuteAsync(Ct)).ShouldSucceed().ShouldBeNull();
    }

    [Fact]
    public async Task Execute_NoFinishedVerdyMatch_ReturnsNull()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        (await harness.GetEvaluationSummary().ExecuteAsync(Ct)).ShouldSucceed().ShouldBeNull();
    }

    [Fact]
    public async Task Execute_VerdyNotRegisteredWithMatches_Fails()
    {
        var harness = new Harness(registerVerdy: false);
        ScheduleScenario.Seed(harness);

        (await harness.GetEvaluationSummary().ExecuteAsync(Ct)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
    }

    private static MatchEvaluation Row(Harness harness, EvaluationSubject subject) =>
        harness.Evaluations.Items.Single(e => e.MatchId == ScheduleScenario.NextMatchId && e.Subject == subject);
}
