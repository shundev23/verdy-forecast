using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Predictions;

public class MyPredictionTests
{
    private const int MatchIdValue = 10;
    private static readonly TeamId _verdy = new(1);
    private static readonly TeamId _opponent = new(2);
    private static readonly TeamId _otherTeam = new(3);

    // ---- 作る ----

    [Fact]
    public void Create_OneSecondBeforeKickoff_Succeeds()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -1);

        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock).ShouldSucceed();

        prediction.MatchId.ShouldBe(new MatchId(MatchIdValue));
        prediction.Choice.ShouldBe(TeamOutcome.Win);
        prediction.PredictedScore.ShouldBe(Make.TeamScoreOf(2, 1));
        prediction.Percentages.ShouldBeNull();
        prediction.EnteredAt.ShouldBe(clock.GetUtcNow());
        prediction.UpdatedAt.ShouldBe(clock.GetUtcNow());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Create_AtOrAfterKickoff_FailsWithLocked(int secondsFromKickoff)
    {
        var match = VerdyHomeMatch();

        CreateWin(match, ClockAt(match, secondsFromKickoff)).ShouldFailWith(PredictionErrors.Locked);
    }

    [Fact]
    public void Create_PostponedMatch_FailsWithLocked()
    {
        var match = VerdyHomeMatch();
        match.Postpone().ShouldSucceed();

        CreateWin(match, ClockAt(match, secondsFromKickoff: -86_400)).ShouldFailWith(PredictionErrors.Locked);
    }

    [Fact]
    public void Create_RescheduledMatchBeforeNewKickoff_Succeeds()
    {
        var match = VerdyHomeMatch();
        var clockAfterOriginalKickoff = ClockAt(match, secondsFromKickoff: 3_600);
        match.Postpone().ShouldSucceed();
        match.Reschedule(Make.KickoffAt(day: 30, hour: 10)).ShouldSucceed();

        CreateWin(match, clockAfterOriginalKickoff).ShouldSucceed();
    }

    [Fact]
    public void Create_SuspendedMatchRescheduledBeforeNewKickoff_FailsWithLocked()
    {
        // 始まってから中断した試合は、日時を決め直しても、新しいキックオフの前に入れられない（3-2c。途中のスコアを見てから入れられないように）
        var match = VerdyHomeMatch();
        var clockAfterOriginalKickoff = ClockAt(match, secondsFromKickoff: 3_600);
        match.Suspend().ShouldSucceed();
        match.Reschedule(Make.KickoffAt(day: 30, hour: 10)).ShouldSucceed();

        CreateWin(match, clockAfterOriginalKickoff).ShouldFailWith(PredictionErrors.Locked);
    }

    [Fact]
    public void Create_FinishedMatch_FailsWithLocked()
    {
        var match = VerdyHomeMatch();
        match.RecordResult(Make.ScoreOf(1, 0)).ShouldSucceed();

        CreateWin(match, ClockAt(match, secondsFromKickoff: -60)).ShouldFailWith(PredictionErrors.Locked);
    }

    [Fact]
    public void Create_VerdyIsAwayTeam_Succeeds()
    {
        var match = Make.ScheduledMatch(_opponent, _verdy).WithId(MatchIdValue);

        CreateWin(match, ClockAt(match, secondsFromKickoff: -1)).ShouldSucceed();
    }

    [Fact]
    public void Create_MatchWithoutVerdy_FailsWithNotVerdyMatch()
    {
        var match = Make.ScheduledMatch(_opponent, _otherTeam).WithId(MatchIdValue);

        CreateWin(match, ClockAt(match, secondsFromKickoff: -1)).ShouldFailWith(PredictionErrors.NotVerdyMatch);
    }

    [Theory]
    [InlineData(1, 1)] // 3択と合わないスコア
    [InlineData(11, 0)] // 多すぎる得点
    public void Create_AfterKickoffWithInvalidContent_FailsWithLocked(int goalsFor, int goalsAgainst)
    {
        var match = VerdyHomeMatch();

        MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(goalsFor, goalsAgainst), null, ClockAt(match, secondsFromKickoff: 0))
            .ShouldFailWith(PredictionErrors.Locked);
    }

    [Theory]
    [InlineData(TeamOutcome.Win, 2, 1)]
    [InlineData(TeamOutcome.Draw, 0, 0)]
    [InlineData(TeamOutcome.Draw, 2, 2)]
    [InlineData(TeamOutcome.Loss, 0, 1)]
    public void Create_ScoreMatchesChoice_Succeeds(TeamOutcome choice, int goalsFor, int goalsAgainst)
    {
        var match = VerdyHomeMatch();

        MyPrediction.Create(match, _verdy, choice, Make.TeamScoreOf(goalsFor, goalsAgainst), null, ClockAt(match, -1)).ShouldSucceed();
    }

    [Theory]
    [InlineData(TeamOutcome.Win, 1, 1)]
    [InlineData(TeamOutcome.Win, 0, 1)]
    [InlineData(TeamOutcome.Draw, 2, 1)]
    [InlineData(TeamOutcome.Loss, 1, 0)]
    public void Create_ScoreDoesNotMatchChoice_Fails(TeamOutcome choice, int goalsFor, int goalsAgainst)
    {
        var match = VerdyHomeMatch();

        MyPrediction.Create(match, _verdy, choice, Make.TeamScoreOf(goalsFor, goalsAgainst), null, ClockAt(match, -1))
            .ShouldFailWith(PredictionErrors.ScoreDoesNotMatchChoice);
    }

    [Theory]
    [InlineData(TeamOutcome.Win, 10, 9)]
    [InlineData(TeamOutcome.Loss, 9, 10)]
    public void Create_GoalsAtMax_Succeeds(TeamOutcome choice, int goalsFor, int goalsAgainst)
    {
        // 予想スコアは各チーム10点まで（作業指示書 D10。モデルが計算するスコアの分布と同じ範囲）
        var match = VerdyHomeMatch();

        MyPrediction.Create(match, _verdy, choice, Make.TeamScoreOf(goalsFor, goalsAgainst), null, ClockAt(match, -1)).ShouldSucceed();
    }

    [Theory]
    [InlineData(TeamOutcome.Win, 11, 0)]
    [InlineData(TeamOutcome.Loss, 0, 11)]
    [InlineData(TeamOutcome.Draw, 11, 0)] // 3択と合わないスコアでも、得点の多すぎるほうを先に伝える
    public void Create_OverMaxGoals_FailsWithTooManyGoals(TeamOutcome choice, int goalsFor, int goalsAgainst)
    {
        var match = VerdyHomeMatch();

        MyPrediction.Create(match, _verdy, choice, Make.TeamScoreOf(goalsFor, goalsAgainst), null, ClockAt(match, -1))
            .ShouldFailWith(PredictionErrors.TooManyGoals);
    }

    [Fact]
    public void Create_ChoiceTiedForHighestPercentage_Succeeds()
    {
        var match = VerdyHomeMatch();

        MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(1, 0), Make.PercentagesOf(40, 40, 20), ClockAt(match, -1))
            .ShouldSucceed();
    }

    [Theory]
    [InlineData(TeamOutcome.Win, 2, 1, 30, 50, 20)]
    [InlineData(TeamOutcome.Loss, 0, 2, 40, 30, 30)]
    public void Create_ChoiceNotHighestPercentage_Fails(TeamOutcome choice, int goalsFor, int goalsAgainst, int win, int draw, int loss)
    {
        var match = VerdyHomeMatch();

        MyPrediction.Create(match, _verdy, choice, Make.TeamScoreOf(goalsFor, goalsAgainst), Make.PercentagesOf(win, draw, loss), ClockAt(match, -1))
            .ShouldFailWith(PredictionErrors.ChoiceNotHighest);
    }

    [Fact]
    public void Create_UndefinedChoice_Throws()
    {
        var match = VerdyHomeMatch();

        Should.Throw<ArgumentOutOfRangeException>(() =>
            MyPrediction.Create(match, _verdy, (TeamOutcome)99, Make.TeamScoreOf(1, 0), null, ClockAt(match, -1))).ParamName.ShouldBe("choice");
    }

    // ---- 評価に使う確率（作業指示書 D8） ----

    [Theory]
    [InlineData(TeamOutcome.Win, 2, 1, 60, 25, 15)]
    [InlineData(TeamOutcome.Draw, 1, 1, 20, 60, 20)]
    [InlineData(TeamOutcome.Loss, 0, 1, 15, 25, 60)]
    public void Create_WithoutPercentages_ConvertsByRuleV1(TeamOutcome choice, int goalsFor, int goalsAgainst, int win, int draw, int loss)
    {
        var match = VerdyHomeMatch();

        var prediction = MyPrediction.Create(match, _verdy, choice, Make.TeamScoreOf(goalsFor, goalsAgainst), null, ClockAt(match, -1)).ShouldSucceed();

        prediction.EvaluationPercentages.ShouldBe(Make.PercentagesOf(win, draw, loss));
        prediction.EvaluationSource.ShouldBe(EvaluationPercentagesSource.ConvertedByRuleV1);
    }

    [Fact]
    public void Create_WithPercentages_UsesEnteredValuesForEvaluation()
    {
        var match = VerdyHomeMatch();

        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(70, 20, 10), ClockAt(match, -1))
            .ShouldSucceed();

        prediction.Percentages.ShouldBe(Make.PercentagesOf(70, 20, 10));
        prediction.EvaluationPercentages.ShouldBe(Make.PercentagesOf(70, 20, 10));
        prediction.EvaluationSource.ShouldBe(EvaluationPercentagesSource.Entered);
    }

    // ---- 変える ----

    [Fact]
    public void Change_OneSecondBeforeKickoff_UpdatesValuesAndKeepsEnteredAt()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -3_600);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        var enteredAt = prediction.EnteredAt;
        clock.SetUtcNow(match.Kickoff.Utc.AddSeconds(-1));

        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), Make.PercentagesOf(30, 40, 30), clock).ShouldSucceed();

        prediction.Choice.ShouldBe(TeamOutcome.Draw);
        prediction.PredictedScore.ShouldBe(Make.TeamScoreOf(1, 1));
        prediction.Percentages.ShouldBe(Make.PercentagesOf(30, 40, 30));
        prediction.EvaluationPercentages.ShouldBe(Make.PercentagesOf(30, 40, 30));
        prediction.EvaluationSource.ShouldBe(EvaluationPercentagesSource.Entered);
        prediction.EnteredAt.ShouldBe(enteredAt);
        prediction.UpdatedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Change_AtOrAfterKickoff_FailsAndKeepsValues(int secondsFromKickoff)
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.SetUtcNow(match.Kickoff.Utc.AddSeconds(secondsFromKickoff));

        prediction.Change(match, TeamOutcome.Loss, Make.TeamScoreOf(0, 3), null, clock).ShouldFailWith(PredictionErrors.Locked);

        ShouldBeUnchangedWin(prediction, updatedAt: match.Kickoff.Utc.AddSeconds(-60));
    }

    [Fact]
    public void Change_PostponedMatch_FailsWithLocked()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        match.Postpone().ShouldSucceed();

        prediction.Change(match, TeamOutcome.Loss, Make.TeamScoreOf(0, 3), null, clock).ShouldFailWith(PredictionErrors.Locked);
    }

    [Fact]
    public void Change_InvalidContent_FailsAndKeepsValues()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(30));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(1, 1), null, clock).ShouldFailWith(PredictionErrors.ScoreDoesNotMatchChoice);

        ShouldBeUnchangedWin(prediction, updatedAt: match.Kickoff.Utc.AddSeconds(-60));
    }

    [Fact]
    public void Change_OverMaxGoals_FailsAndKeepsValues()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(30));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(11, 0), null, clock).ShouldFailWith(PredictionErrors.TooManyGoals);

        ShouldBeUnchangedWin(prediction, updatedAt: match.Kickoff.Utc.AddSeconds(-60));
    }

    [Theory]
    [InlineData(1, 1)] // 3択と合わないスコア
    [InlineData(11, 0)] // 多すぎる得点
    public void Change_AfterKickoffWithInvalidContent_FailsWithLocked(int goalsFor, int goalsAgainst)
    {
        // ロックの判定が先。内容の誤りより、ロック中であることを伝える
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(60));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(goalsFor, goalsAgainst), null, clock).ShouldFailWith(PredictionErrors.Locked);

        ShouldBeUnchangedWin(prediction, updatedAt: match.Kickoff.Utc.AddSeconds(-60));
    }

    [Fact]
    public void Change_UndefinedChoice_Throws()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();

        Should.Throw<ArgumentOutOfRangeException>(() =>
            prediction.Change(match, (TeamOutcome)99, Make.TeamScoreOf(1, 0), null, clock)).ParamName.ShouldBe("choice");
    }

    [Fact]
    public void Change_RemovingPercentages_ConvertsByRuleV1()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(70, 20, 10), clock).ShouldSucceed();

        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();

        prediction.Percentages.ShouldBeNull();
        prediction.EvaluationPercentages.ShouldBe(Make.PercentagesOf(20, 60, 20));
        prediction.EvaluationSource.ShouldBe(EvaluationPercentagesSource.ConvertedByRuleV1);
    }

    [Fact]
    public void Change_SameContent_KeepsUpdatedAt()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(30));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock).ShouldSucceed();

        ShouldBeUnchangedWin(prediction, updatedAt: match.Kickoff.Utc.AddSeconds(-60));
    }

    [Fact]
    public void Change_SamePercentagesAsNewValues_KeepsUpdatedAt()
    {
        // ％は record なので、別に作った同じ値は同じ内容とみなす
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(70, 20, 10), clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(30));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(70, 20, 10), clock).ShouldSucceed();

        prediction.UpdatedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-60));
    }

    [Fact]
    public void Change_OnlyScoreDiffers_Updates()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(30));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(3, 1), null, clock).ShouldSucceed();

        prediction.PredictedScore.ShouldBe(Make.TeamScoreOf(3, 1));
        prediction.UpdatedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-30));
    }

    [Fact]
    public void Change_OnlyPercentagesDiffer_Updates()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(30));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(50, 30, 20), clock).ShouldSucceed();

        prediction.Percentages.ShouldBe(Make.PercentagesOf(50, 30, 20));
        prediction.EvaluationSource.ShouldBe(EvaluationPercentagesSource.Entered);
        prediction.UpdatedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-30));
    }

    [Fact]
    public void Change_DifferentMatch_Throws()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        var otherMatch = Make.ScheduledMatch(_verdy, _opponent).WithId(MatchIdValue + 1);

        Should.Throw<ArgumentException>(() => prediction.Change(otherMatch, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock)).ParamName.ShouldBe("match");
    }

    // ---- 消す ----

    [Fact]
    public void CheckCanDelete_OneSecondBeforeKickoff_Succeeds()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.SetUtcNow(match.Kickoff.Utc.AddSeconds(-1));

        prediction.CheckCanDelete(match, clock).ShouldSucceed();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void CheckCanDelete_AtOrAfterKickoff_FailsWithLocked(int secondsFromKickoff)
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.SetUtcNow(match.Kickoff.Utc.AddSeconds(secondsFromKickoff));

        prediction.CheckCanDelete(match, clock).ShouldFailWith(PredictionErrors.Locked);
    }

    [Fact]
    public void CheckCanDelete_DifferentMatch_Throws()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        var otherMatch = Make.ScheduledMatch(_verdy, _opponent).WithId(MatchIdValue + 1);

        Should.Throw<ArgumentException>(() => prediction.CheckCanDelete(otherMatch, clock)).ParamName.ShouldBe("match");
    }

    [Fact]
    public void CheckCanDelete_AfterModelRevealed_FailsWithModelRevealed()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);

        prediction.CheckCanDelete(match, clock).ShouldFailWith(PredictionErrors.ModelRevealed);
    }

    [Fact]
    public void CheckCanDelete_AfterKickoffAndModelRevealed_FailsWithLocked()
    {
        // ロックの判定が先
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.SetUtcNow(match.Kickoff.Utc);

        prediction.CheckCanDelete(match, clock).ShouldFailWith(PredictionErrors.Locked);
    }

    // ---- モデルの予想を見せた日時（脅威モデルの T11） ----

    [Fact]
    public void Create_ModelNotRevealedYet()
    {
        var match = VerdyHomeMatch();
        var prediction = CreateWin(match, ClockAt(match, secondsFromKickoff: -60)).ShouldSucceed();

        prediction.ModelRevealedAt.ShouldBeNull();
        prediction.SnapshotAtModelReveal.ShouldBeNull();
        prediction.ChangedAfterModelRevealed.ShouldBeFalse();
    }

    [Fact]
    public void RecordModelRevealed_FirstTime_TakesSnapshotOfCurrentContent()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -120);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(10));
        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), Make.PercentagesOf(30, 40, 30), clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.RecordModelRevealed(clock);

        var snapshot = prediction.SnapshotAtModelReveal.ShouldNotBeNull();
        snapshot.Choice.ShouldBe(TeamOutcome.Draw);
        snapshot.PredictedScore.ShouldBe(Make.TeamScoreOf(1, 1));
        snapshot.Percentages.ShouldBe(Make.PercentagesOf(30, 40, 30));
        snapshot.EvaluationPercentages.ShouldBe(Make.PercentagesOf(30, 40, 30));
        snapshot.EvaluationSource.ShouldBe(EvaluationPercentagesSource.Entered);

        // 写しの日時は、見せた日時ではなく、その中身にした日時（答え合わせで、キックオフより前かを確かめる）
        snapshot.UpdatedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-110));
        prediction.ModelRevealedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-100));
    }

    [Fact]
    public void RecordModelRevealed_WithoutPercentages_SnapshotKeepsConvertedPercentages()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();

        prediction.RecordModelRevealed(clock);

        var snapshot = prediction.SnapshotAtModelReveal.ShouldNotBeNull();
        snapshot.Percentages.ShouldBeNull();
        snapshot.EvaluationPercentages.ShouldBe(Make.PercentagesOf(60, 25, 15));
        snapshot.EvaluationSource.ShouldBe(EvaluationPercentagesSource.ConvertedByRuleV1);
    }

    [Fact]
    public void RecordModelRevealed_SecondTimeAfterChange_KeepsFirstSnapshot()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromSeconds(10));
        prediction.Change(match, TeamOutcome.Loss, Make.TeamScoreOf(0, 1), null, clock).ShouldSucceed();

        prediction.RecordModelRevealed(clock);

        var snapshot = prediction.SnapshotAtModelReveal.ShouldNotBeNull();
        snapshot.Choice.ShouldBe(TeamOutcome.Win);
        snapshot.PredictedScore.ShouldBe(Make.TeamScoreOf(2, 1));
        snapshot.UpdatedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-60));
        prediction.ModelRevealedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-60));
    }

    [Fact]
    public void RecordModelRevealed_FirstTime_RecordsNow()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.RecordModelRevealed(clock);

        prediction.ModelRevealedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-50));
    }

    [Fact]
    public void RecordModelRevealed_SecondTime_KeepsFirstTime()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.RecordModelRevealed(clock);

        prediction.ModelRevealedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-60));
    }

    [Fact]
    public void RecordModelRevealed_FirstTimeAfterKickoff_IsRecordedButNotCountedAsChangedAfter()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.SetUtcNow(match.Kickoff.Utc.AddSeconds(1));

        prediction.RecordModelRevealed(clock);

        prediction.ModelRevealedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(1));
        prediction.ChangedAfterModelRevealed.ShouldBeFalse();

        // キックオフのあとは変えられないので、写しは最後の予想と同じ
        var snapshot = prediction.SnapshotAtModelReveal.ShouldNotBeNull();
        snapshot.PredictedScore.ShouldBe(prediction.PredictedScore);
        snapshot.UpdatedAt.ShouldBe(prediction.UpdatedAt);
    }

    [Fact]
    public void ChangedAfterModelRevealed_ChangedOneTickAfterReveal_IsTrue()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromTicks(1));

        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();

        prediction.ChangedAfterModelRevealed.ShouldBeTrue();
    }

    [Fact]
    public void ChangedAfterModelRevealed_ChangedBeforeRevealAtSameInstant_IsFalse()
    {
        // 見せる前に変えたので、写しは変えたあとの中身になる
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(10));
        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();

        prediction.RecordModelRevealed(clock);

        prediction.ChangedAfterModelRevealed.ShouldBeFalse();
    }

    [Fact]
    public void ChangedAfterModelRevealed_ChangedAfterRevealAtSameInstant_IsTrue()
    {
        // 日時ではなく中身で比べるので、見せたのと同じ時刻に変えても、変えたことになる
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);

        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();

        prediction.ChangedAfterModelRevealed.ShouldBeTrue();
    }

    [Fact]
    public void ChangedAfterModelRevealed_OnlyScoreChanged_IsTrue()
    {
        // 3択は同じ（勝ち）で、予想スコアだけが違う
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(3, 1), null, clock).ShouldSucceed();

        prediction.ChangedAfterModelRevealed.ShouldBeTrue();
    }

    [Fact]
    public void ChangedAfterModelRevealed_OnlyPercentagesChanged_IsTrue()
    {
        // 3択と予想スコアは同じで、％だけを入れた
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(50, 30, 20), clock).ShouldSucceed();

        prediction.ChangedAfterModelRevealed.ShouldBeTrue();
    }

    [Fact]
    public void ChangedAfterModelRevealed_EnteredPercentagesAdjusted_IsTrue()
    {
        // 3択と予想スコアは同じで、入れた％だけをモデルに寄せた（％の出どころは、どちらも入れた値）
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(50, 30, 20), clock)
            .ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(45, 35, 20), clock).ShouldSucceed();

        prediction.ChangedAfterModelRevealed.ShouldBeTrue();
    }

    [Fact]
    public void ChangedAfterModelRevealed_EnteredPercentagesEqualToConversion_IsTrue()
    {
        // ％なし（D8 のルールで 60/25/15）から、同じ値の％を入れた。評価に使う確率は同じだが、入れた％が変わったので、変えたことになる
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1), Make.PercentagesOf(60, 25, 15), clock).ShouldSucceed();

        prediction.EvaluationPercentages.ShouldBe(prediction.SnapshotAtModelReveal.ShouldNotBeNull().EvaluationPercentages);
        prediction.ChangedAfterModelRevealed.ShouldBeTrue();
    }

    [Fact]
    public void ChangedAfterModelRevealed_ChangedAndRevertedAfterReveal_IsFalse()
    {
        // 変えて元に戻したときは、見る前の予想と最後の予想が同じなので、変えていないとみなす（3-2b-2 の方針で決めたこと）
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromSeconds(10));
        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock).ShouldSucceed();

        prediction.ChangedAfterModelRevealed.ShouldBeFalse();
        prediction.UpdatedAt.ShouldBe(match.Kickoff.Utc.AddSeconds(-40));
    }

    [Fact]
    public void ChangedAfterModelRevealed_ChangedOnlyBeforeReveal_IsFalse()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(10));
        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.RecordModelRevealed(clock);

        prediction.ChangedAfterModelRevealed.ShouldBeFalse();
    }

    [Fact]
    public void ChangedAfterModelRevealed_SameContentAfterReveal_IsFalse()
    {
        var match = VerdyHomeMatch();
        var clock = ClockAt(match, secondsFromKickoff: -60);
        var prediction = CreateWin(match, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromSeconds(10));

        prediction.Change(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock).ShouldSucceed();

        prediction.ChangedAfterModelRevealed.ShouldBeFalse();
    }

    // ---- テスト用の補助 ----

    // 試合の状態を変えるテストがあるので、テストごとに新しい試合を作る
    private static Match VerdyHomeMatch() => Make.ScheduledMatch(_verdy, _opponent).WithId(MatchIdValue);

    private static FakeTimeProvider ClockAt(Match match, int secondsFromKickoff) =>
        new(match.Kickoff.Utc.AddSeconds(secondsFromKickoff));

    private static Result<MyPrediction> CreateWin(Match match, TimeProvider clock) =>
        MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock);

    private static void ShouldBeUnchangedWin(MyPrediction prediction, DateTimeOffset updatedAt)
    {
        prediction.Choice.ShouldBe(TeamOutcome.Win);
        prediction.PredictedScore.ShouldBe(Make.TeamScoreOf(2, 1));
        prediction.Percentages.ShouldBeNull();
        prediction.EvaluationPercentages.ShouldBe(Make.PercentagesOf(60, 25, 15));
        prediction.EvaluationSource.ShouldBe(EvaluationPercentagesSource.ConvertedByRuleV1);
        prediction.UpdatedAt.ShouldBe(updatedAt);
    }
}
