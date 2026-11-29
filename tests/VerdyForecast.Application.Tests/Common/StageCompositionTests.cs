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
}
