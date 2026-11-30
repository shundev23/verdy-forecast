using VerdyForecast.Application.Common;
using VerdyForecast.Application.Tests.TestSupport;

namespace VerdyForecast.Application.Tests.Common;

/// <summary>
/// 試合後の処理（3-2c）は、いくつかの段階（StageAsync）と処理済みのメッセージの記録を、1回の保存（1つのトランザクション）にまとめる。
/// その前提（段階は保存せず、まとめて1回で保存できる）を確かめる。
/// </summary>
public class StageCompositionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RatingsAndForecastStages_AreSavedTogetherOnce()
    {
        var harness = ScheduleScenario.Create();

        var ratings = (await harness.RecalculateRatings().StageAsync(Ct)).ShouldSucceed();
        var forecast = (await harness.UpdateForecast().StageAsync(Ct)).ShouldSucceed();
        harness.Database.SaveCount.ShouldBe(0);
        await harness.Database.SaveChangesAsync(Ct);

        ratings.Outcome.ShouldBe(StageOutcome.Changed);
        forecast.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task EvaluationStage_IsSavedOnceTogetherWithOtherWrite()
    {
        // 答え合わせは、RatingsRecalculated のメッセージで、ほかの段階とは別に動く（3-2c）。
        // 処理済みの記録の代わりに、ほかの書き込み1つと合わせて、1回で保存できることを確かめる
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        harness.ResetSaveCount();

        var evaluation = (await harness.EvaluateMatches().StageAsync(Ct)).ShouldSucceed();
        await harness.TeamRatings.ReplaceAllAsync(Make.NameOf("v1"), [], Ct);
        harness.Database.SaveCount.ShouldBe(0);
        await harness.Database.SaveChangesAsync(Ct);

        evaluation.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }
}
