using VerdyForecast.Application.Common;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Application.Tests.Predictions;

/// <summary>画面 S2 の自分の予想。試合は Harness の ID 10（指定がなければ、ヴェルディのホーム）。時計は、キックオフの1日前から始まる。</summary>
public class GetMyPredictionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NoPredictionYet_ReturnsMatchWithoutPrediction()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var view = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.MatchId.ShouldBe(Harness.MatchId);
        view.Kickoff.ShouldBe(Harness.Kickoff);
        view.Season.ShouldBe(Season.Create("2026-27").ShouldSucceed());
        view.Status.ShouldBe(MatchStatus.Scheduled);
        view.VerdySide.ShouldBe(Side.Home);
        view.OpponentId.ShouldBe(Harness.Opponent);
        view.OpponentName.ShouldBe(Make.NameOf("相手のチーム"));
        view.IsOpen.ShouldBeTrue();
        view.Prediction.ShouldBeNull();
    }

    [Fact]
    public async Task Execute_WithPrediction_ReturnsDetails()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        await SaveAsync(harness, TeamOutcome.Win, 2, 1, 50, 30, 20);

        var details = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed().Prediction.ShouldNotBeNull();

        details.Choice.ShouldBe(TeamOutcome.Win);
        details.PredictedScore.ShouldBe(Make.TeamScoreOf(2, 1));
        details.Percentages.ShouldBe(Make.PercentagesOf(50, 30, 20));
        details.EvaluationPercentages.ShouldBe(Make.PercentagesOf(50, 30, 20));
        details.EvaluationSource.ShouldBe(EvaluationPercentagesSource.Entered);
        details.EnteredAt.ShouldBe(Harness.Kickoff.AddDays(-1));
        details.UpdatedAt.ShouldBe(Harness.Kickoff.AddDays(-1));
        details.ModelRevealedAt.ShouldBeNull();
        details.SnapshotAtModelReveal.ShouldBeNull();
        details.ChangedAfterModelRevealed.ShouldBeFalse();
        details.CanDelete.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_WithoutPercentages_ReturnsConvertedEvaluationPercentages()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        await SaveAsync(harness, TeamOutcome.Win, 2, 1);

        var details = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed().Prediction.ShouldNotBeNull();

        details.Percentages.ShouldBeNull();
        details.EvaluationPercentages.ShouldBe(Make.PercentagesOf(60, 25, 15));
        details.EvaluationSource.ShouldBe(EvaluationPercentagesSource.ConvertedByRuleV1);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public async Task Execute_AroundKickoff_IsOpenAndCanDeleteUntilKickoff(int secondsFromKickoff, bool open)
    {
        // キックオフのあとの S2 は見るだけ（次の試合でなくなっても、この取得で出せる）
        var harness = new Harness();
        harness.SeedScheduledMatch();
        await SaveAsync(harness, TeamOutcome.Win, 2, 1);
        harness.SetClockToKickoff(secondsFromKickoff);

        var view = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.IsOpen.ShouldBe(open);
        view.Prediction.ShouldNotBeNull().CanDelete.ShouldBe(open);
    }

    [Fact]
    public async Task Execute_SuspendedAndRescheduledMatch_IsNotOpenBeforeNewKickoff()
    {
        // 始まってから中断して、日時を決め直した試合。予定の状態で、キックオフは先だが、見るだけ（3-2c）
        var harness = new Harness();
        var match = harness.SeedScheduledMatch();
        match.Suspend().ShouldSucceed();
        match.Reschedule(KickoffTime.From(Harness.Kickoff.AddDays(3))).ShouldSucceed();

        var view = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        (view.Status, view.Kickoff, view.IsOpen).ShouldBe((MatchStatus.Scheduled, Harness.Kickoff.AddDays(3), false));
    }

    [Fact]
    public async Task Execute_FinishedMatch_IsNotOpen()
    {
        var harness = new Harness();
        harness.SeedFinishedMatch(1, 0);

        var view = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.Status.ShouldBe(MatchStatus.Finished);
        view.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public async Task Execute_AfterModelRevealedAndChanged_ShowsSnapshotAndCannotDelete()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        await SaveAsync(harness, TeamOutcome.Win, 2, 1);
        harness.Predictions.Items.Single().RecordModelRevealed(harness.Clock);
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await SaveAsync(harness, TeamOutcome.Draw, 1, 1);

        var details = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed().Prediction.ShouldNotBeNull();

        details.Choice.ShouldBe(TeamOutcome.Draw);
        details.EnteredAt.ShouldBe(Harness.Kickoff.AddDays(-1));
        details.UpdatedAt.ShouldBe(Harness.Kickoff.AddDays(-1).AddMinutes(5));
        details.ModelRevealedAt.ShouldBe(Harness.Kickoff.AddDays(-1));
        var snapshot = details.SnapshotAtModelReveal.ShouldNotBeNull();
        snapshot.Choice.ShouldBe(TeamOutcome.Win);
        snapshot.PredictedScore.ShouldBe(Make.TeamScoreOf(2, 1));
        details.ChangedAfterModelRevealed.ShouldBeTrue();
        details.CanDelete.ShouldBeFalse();
    }

    [Fact]
    public async Task Execute_ClockAdvancingAtKickoff_JudgesOpenAndDeleteAtSameTime()
    {
        // 時計を読むたびに1目盛り進める。読み始めはキックオフの1目盛り前。入れられるかと消せるかを、同じ時刻で決める
        var harness = new Harness();
        harness.SeedScheduledMatch();
        await SaveAsync(harness, TeamOutcome.Win, 2, 1);
        harness.Clock.SetUtcNow(Harness.Kickoff.AddTicks(-1));
        harness.Clock.AutoAdvanceAmount = TimeSpan.FromTicks(1);

        var view = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.IsOpen.ShouldBeTrue();
        view.Prediction.ShouldNotBeNull().CanDelete.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_ModelRevealedAndVersionAvailable_DoesNotCreateOrSaveForecast()
    {
        // 見せたあとでも、取得では予想を作らず、保存もしない（予想を作れるバージョンはあるが、予想はまだない）
        var harness = ScheduleScenario.Create();
        await SaveAsync(harness, TeamOutcome.Win, 2, 1);
        harness.Predictions.Items.Single().RecordModelRevealed(harness.Clock);
        harness.ResetSaveCount();

        (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        harness.Forecasts.Items.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_VerdyAway_ReturnsHomeTeamAsOpponent()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch(home: Harness.OtherTeam, away: Harness.Verdy);

        var view = (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.VerdySide.ShouldBe(Side.Away);
        view.OpponentId.ShouldBe(Harness.OtherTeam);
        view.OpponentName.ShouldBe(Make.NameOf("ほかのチーム"));
    }

    [Fact]
    public async Task Execute_WritesNothing()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        await SaveAsync(harness, TeamOutcome.Win, 2, 1);
        harness.ResetSaveCount();

        (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.Predictions.Items.Single().ModelRevealedAt.ShouldBeNull();
    }

    // ---- 失敗 ----

    [Fact]
    public async Task Execute_MatchNotFound_Fails()
    {
        var harness = new Harness();

        (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldFailWith(ApplicationErrors.MatchNotFound);
    }

    [Fact]
    public async Task Execute_VerdyNotRegistered_Fails()
    {
        var harness = new Harness(registerVerdy: false);
        harness.SeedScheduledMatch(home: Harness.Opponent, away: Harness.OtherTeam);

        (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
    }

    [Fact]
    public async Task Execute_NotVerdyMatch_Fails()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch(home: Harness.Opponent, away: Harness.OtherTeam);

        (await harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct)).ShouldFailWith(PredictionErrors.NotVerdyMatch);
    }

    [Fact]
    public async Task Execute_OpponentTeamMissing_Throws()
    {
        // 試合のチームは、チームの表にある（DB の外部キー）。ないのはデータかプログラムの誤りなので、例外にする
        var harness = new Harness();
        harness.SeedScheduledMatch();
        harness.Teams.Items.RemoveAll(t => t.Id == Harness.Opponent);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.GetMyPrediction().ExecuteAsync(Harness.MatchId, Ct));
    }

    private static async Task SaveAsync(
        Harness harness,
        TeamOutcome choice,
        int verdyGoals,
        int opponentGoals,
        int? win = null,
        int? draw = null,
        int? loss = null)
    {
        var command = new SaveMyPredictionCommand(Harness.MatchId, choice, verdyGoals, opponentGoals, win, draw, loss);
        (await harness.SaveMyPrediction().ExecuteAsync(command, Ct)).ShouldSucceed();
    }
}
