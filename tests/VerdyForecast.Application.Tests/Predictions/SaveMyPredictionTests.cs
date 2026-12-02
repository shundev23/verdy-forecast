using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Application.Tests.Predictions;

public class SaveMyPredictionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- 入れる ----

    [Fact]
    public async Task Execute_NewPredictionOneSecondBeforeKickoff_AddsPredictionAndAuditAndSavesOnce()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        harness.SetClockToKickoff(-1);

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Created);
        var prediction = harness.Predictions.Items.ShouldHaveSingleItem();
        prediction.MatchId.ShouldBe(Harness.MatchId);
        prediction.Choice.ShouldBe(TeamOutcome.Win);
        prediction.PredictedScore.ShouldBe(Make.TeamScoreOf(2, 1));
        prediction.Percentages.ShouldBeNull();
        harness.AuditLog.Entries.ShouldHaveSingleItem().ShouldBe(
            Harness.Kickoff.AddSeconds(-1), AuditTarget.MyPrediction, Harness.MatchId, AuditAction.Created, AuditItem.Choice, AuditItem.PredictedScore);
        ShouldBeSavedOnce(harness);
    }

    [Fact]
    public async Task Execute_NewPredictionWithPercentages_AuditsPercentagesToo()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1, 50, 30, 20), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Created);
        harness.Predictions.Items.ShouldHaveSingleItem().Percentages.ShouldBe(Make.PercentagesOf(50, 30, 20));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems
            .ShouldBe([AuditItem.Choice, AuditItem.PredictedScore, AuditItem.Percentages]);
    }

    [Fact]
    public async Task Execute_VerdyIsAwayTeam_CreatesPredictionFromVerdysSide()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch(home: Harness.Opponent, away: Harness.Verdy);

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Loss, 0, 2), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Created);
        harness.Predictions.Items.ShouldHaveSingleItem().PredictedScore.ShouldBe(Make.TeamScoreOf(0, 2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Execute_NewPredictionAtOrAfterKickoff_FailsWithLockedAndSavesNothing(int secondsFromKickoff)
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        harness.SetClockToKickoff(secondsFromKickoff);

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1), Ct);

        result.ShouldFailWith(PredictionErrors.Locked);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_UnknownMatch_FailsWithMatchNotFound()
    {
        var harness = new Harness();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1), Ct);

        result.ShouldFailWith(ApplicationErrors.MatchNotFound);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_VerdyNotRegistered_FailsWithVerdyNotRegistered()
    {
        var harness = new Harness(registerVerdy: false);
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1), Ct);

        result.ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_MatchWithoutVerdy_FailsWithNotVerdyMatch()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch(home: Harness.Opponent, away: Harness.OtherTeam);

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1), Ct);

        result.ShouldFailWith(PredictionErrors.NotVerdyMatch);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NegativeGoals_FailsWithNegativeGoals()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Loss, -1, 0), Ct);

        result.ShouldFailWith(MatchErrors.NegativeGoals);
        ShouldHaveSavedNothing(harness);
    }

    [Theory]
    [InlineData(50, null, null)]
    [InlineData(null, 50, null)]
    [InlineData(null, null, 50)]
    [InlineData(null, 50, 50)]
    [InlineData(50, null, 50)]
    [InlineData(50, 50, null)]
    public async Task Execute_SomePercentagesMissing_FailsWithPercentagesIncomplete(int? win, int? draw, int? loss)
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1, win, draw, loss), Ct);

        result.ShouldFailWith(ApplicationErrors.PercentagesIncomplete);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_PercentagesNotTotal100_FailsWithDomainError()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1, 50, 30, 30), Ct);

        result.ShouldFailWith(PredictionErrors.PercentagesNotTotal);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_ScoreDoesNotMatchChoice_FailsWithDomainError()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 1, 1), Ct);

        result.ShouldFailWith(PredictionErrors.ScoreDoesNotMatchChoice);
        ShouldHaveSavedNothing(harness);
    }

    // D8 の％の条件（作業指示書 3-3 で、ユースケースを通しても確かめる）

    [Fact]
    public async Task Execute_PercentageBelowMinimum_FailsWithDomainError()
    {
        // どの結果にも 0% は付けられない（対数損失が無限大にならないように）
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1, 70, 30, 0), Ct);

        result.ShouldFailWith(PredictionErrors.PercentageBelowMinimum);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_ChoiceNotHighestPercentage_FailsWithDomainError()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1, 30, 50, 20), Ct);

        result.ShouldFailWith(PredictionErrors.ChoiceNotHighest);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_TooManyGoals_FailsWithDomainError()
    {
        // 予想スコアは各チーム10点まで（作業指示書 D10）
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 11, 0), Ct);

        result.ShouldFailWith(PredictionErrors.TooManyGoals);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_TooManyGoalsForSavedPrediction_FailsAndKeepsPrediction()
    {
        var harness = await HarnessWithWinPrediction();
        var before = harness.Predictions.Items.Single().PredictedScore;

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Loss, 0, 11), Ct);

        result.ShouldFailWith(PredictionErrors.TooManyGoals);
        harness.Predictions.Items.Single().PredictedScore.ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullCommand_Throws()
    {
        var harness = new Harness();

        (await Should.ThrowAsync<ArgumentNullException>(() => harness.SaveMyPrediction().ExecuteAsync(null!, Ct))).ParamName.ShouldBe("command");
    }

    [Fact]
    public async Task Execute_UndefinedChoiceForNewPrediction_ThrowsAndSavesNothing()
    {
        // 定義されていない値は、プログラムの誤りなので例外
        var harness = new Harness();
        harness.SeedScheduledMatch();

        (await Should.ThrowAsync<ArgumentOutOfRangeException>(() => harness.SaveMyPrediction().ExecuteAsync(Command((TeamOutcome)99, 2, 1), Ct)))
            .ParamName.ShouldBe("command");

        harness.Predictions.Items.ShouldBeEmpty();
        ShouldHaveSavedNothing(harness);
    }

    // ---- 変える ----

    [Fact]
    public async Task Execute_ChangeOneSecondBeforeKickoff_UpdatesAndAuditsChangedItems()
    {
        var harness = await HarnessWithWinPrediction();
        harness.SetClockToKickoff(-1);

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Draw, 1, 1), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        var prediction = harness.Predictions.Items.ShouldHaveSingleItem();
        prediction.Choice.ShouldBe(TeamOutcome.Draw);
        prediction.PredictedScore.ShouldBe(Make.TeamScoreOf(1, 1));
        prediction.UpdatedAt.ShouldBe(Harness.Kickoff.AddSeconds(-1));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ShouldBe(
            Harness.Kickoff.AddSeconds(-1), AuditTarget.MyPrediction, Harness.MatchId, AuditAction.Changed, AuditItem.Choice, AuditItem.PredictedScore);
        ShouldBeSavedOnce(harness);
    }

    [Fact]
    public async Task Execute_ChangeScoreOnly_AuditsOnlyScore()
    {
        var harness = await HarnessWithWinPrediction();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 3, 0), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.PredictedScore]);
    }

    [Fact]
    public async Task Execute_ChangePercentagesOnly_AuditsOnlyPercentages()
    {
        var harness = await HarnessWithWinPrediction();

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1, 60, 30, 10), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Percentages]);
    }

    [Fact]
    public async Task Execute_SameContent_ReturnsUnchangedWithoutAuditOrSave()
    {
        var harness = await HarnessWithWinPrediction();
        var updatedAt = harness.Predictions.Items.Single().UpdatedAt;
        harness.Clock.Advance(TimeSpan.FromMinutes(1));

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        harness.Predictions.Items.Single().UpdatedAt.ShouldBe(updatedAt);
        ShouldHaveSavedNothing(harness);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Execute_ChangeAtOrAfterKickoff_FailsWithLockedAndKeepsPrediction(int secondsFromKickoff)
    {
        var harness = await HarnessWithWinPrediction();
        harness.SetClockToKickoff(secondsFromKickoff);

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Loss, 0, 3), Ct);

        result.ShouldFailWith(PredictionErrors.Locked);
        harness.Predictions.Items.ShouldHaveSingleItem().Choice.ShouldBe(TeamOutcome.Win);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_UndefinedChoiceForSavedPrediction_ThrowsAndKeepsPrediction()
    {
        var harness = await HarnessWithWinPrediction();

        (await Should.ThrowAsync<ArgumentOutOfRangeException>(() => harness.SaveMyPrediction().ExecuteAsync(Command((TeamOutcome)99, 2, 1), Ct)))
            .ParamName.ShouldBe("command");

        harness.Predictions.Items.ShouldHaveSingleItem().Choice.ShouldBe(TeamOutcome.Win);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_ChangeAfterModelRevealed_SucceedsAndIsMarkedAsChangedAfterReveal()
    {
        var harness = await HarnessWithWinPrediction();
        harness.Predictions.Items.Single().RecordModelRevealed(harness.Clock);
        harness.Clock.Advance(TimeSpan.FromMinutes(1));

        var result = await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Draw, 0, 0), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Predictions.Items.Single().ChangedAfterModelRevealed.ShouldBeTrue();
    }

    // ---- テスト用の補助 ----

    private static SaveMyPredictionCommand Command(
        TeamOutcome choice,
        int verdyGoals,
        int opponentGoals,
        int? win = null,
        int? draw = null,
        int? loss = null) =>
        new(Harness.MatchId, choice, verdyGoals, opponentGoals, win, draw, loss);

    // 勝ち（2-1、％なし）の予想を、キックオフの1日前に入れて保存したあとの状態。保存の回数と監査ログは数え直す
    private static async Task<Harness> HarnessWithWinPrediction()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();
        (await harness.SaveMyPrediction().ExecuteAsync(Command(TeamOutcome.Win, 2, 1), Ct)).ShouldSucceed();
        return harness.ResetSaveCount();
    }

    private static void ShouldBeSavedOnce(Harness harness)
    {
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    private static void ShouldHaveSavedNothing(Harness harness)
    {
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }
}
