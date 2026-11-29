using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Application.Tests.Predictions;

public class DeleteMyPredictionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_OneSecondBeforeKickoff_RemovesPredictionAndAuditsAndSavesOnce()
    {
        var harness = await HarnessWithPrediction(win: 50, draw: 30, loss: 20);
        harness.SetClockToKickoff(-1);

        var result = await harness.DeleteMyPrediction().ExecuteAsync(Harness.MatchId, Ct);

        result.ShouldSucceed();
        harness.Predictions.Items.ShouldBeEmpty();
        harness.AuditLog.Entries.ShouldHaveSingleItem().ShouldBe(
            Harness.Kickoff.AddSeconds(-1),
            AuditTarget.MyPrediction,
            Harness.MatchId,
            AuditAction.Deleted,
            AuditItem.Choice,
            AuditItem.PredictedScore,
            AuditItem.Percentages);
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_ClockAdvancesWhileDeleting_AuditTimeIsReadBeforeLockCheck()
    {
        // 時計を読むたびに1秒進める。監査ログの日時（キックオフの2秒前）は、消してよいかを確かめる時刻（1秒前）より前に読むので、
        // 受け付けた削除は、必ずキックオフより前の日時で残る
        var harness = await HarnessWithPrediction();
        harness.SetClockToKickoff(-2);
        harness.Clock.AutoAdvanceAmount = TimeSpan.FromSeconds(1);

        var result = await harness.DeleteMyPrediction().ExecuteAsync(Harness.MatchId, Ct);

        result.ShouldSucceed();
        harness.AuditLog.Entries.ShouldHaveSingleItem().OccurredAt.ShouldBe(Harness.Kickoff.AddSeconds(-2));
    }

    [Fact]
    public async Task Execute_PredictionWithoutPercentages_AuditsChoiceAndScore()
    {
        var harness = await HarnessWithPrediction();

        (await harness.DeleteMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Choice, AuditItem.PredictedScore]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Execute_AtOrAfterKickoff_FailsWithLockedAndKeepsPrediction(int secondsFromKickoff)
    {
        var harness = await HarnessWithPrediction();
        harness.SetClockToKickoff(secondsFromKickoff);

        var result = await harness.DeleteMyPrediction().ExecuteAsync(Harness.MatchId, Ct);

        result.ShouldFailWith(PredictionErrors.Locked);
        ShouldKeepPrediction(harness);
    }

    [Fact]
    public async Task Execute_AfterModelRevealed_FailsWithModelRevealedAndKeepsPrediction()
    {
        var harness = await HarnessWithPrediction();
        harness.Predictions.Items.Single().RecordModelRevealed(harness.Clock);

        var result = await harness.DeleteMyPrediction().ExecuteAsync(Harness.MatchId, Ct);

        result.ShouldFailWith(PredictionErrors.ModelRevealed);
        ShouldKeepPrediction(harness);
    }

    [Fact]
    public async Task Execute_UnknownMatch_FailsWithMatchNotFound()
    {
        var harness = await HarnessWithPrediction();

        var result = await harness.DeleteMyPrediction().ExecuteAsync(new MatchId(Harness.MatchId.Value + 1), Ct);

        result.ShouldFailWith(ApplicationErrors.MatchNotFound);
        ShouldKeepPrediction(harness);
    }

    [Fact]
    public async Task Execute_NoPrediction_FailsWithPredictionNotFound()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.DeleteMyPrediction().ExecuteAsync(Harness.MatchId, Ct);

        result.ShouldFailWith(ApplicationErrors.PredictionNotFound);
        harness.Database.SaveCount.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    // 勝ち（2-1）の予想を、キックオフの1日前に入れて保存したあとの状態。保存の回数と監査ログは数え直す
    private static async Task<Harness> HarnessWithPrediction(int? win = null, int? draw = null, int? loss = null)
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        var command = new SaveMyPredictionCommand(Harness.MatchId, TeamOutcome.Win, 2, 1, win, draw, loss);
        (await harness.SaveMyPrediction().ExecuteAsync(command, Ct)).ShouldSucceed();
        return harness.ResetSaveCount();
    }

    private static void ShouldKeepPrediction(Harness harness)
    {
        harness.Predictions.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }
}
