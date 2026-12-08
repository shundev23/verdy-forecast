using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Evaluation;

public class EvaluatorTests
{
    private const double Tolerance = 1e-6;
    private const int MatchIdValue = 10;
    private static readonly TeamId _verdy = new(1);
    private static readonly TeamId _opponent = new(2);
    private static readonly TeamId _otherTeam = new(3);

    // ---- 自分の予想 ----

    [Fact]
    public void EvaluateMyPrediction_WinWithoutPercentages_UsesRuleV1Probabilities()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));
        match.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        var evaluation = Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final,match, _verdy).ShouldSucceed();

        // 60 / 25 / 15 で、結果が勝ち: RPS = ½ ×｛(0.6 − 1)² + (0.85 − 1)²｝ = 0.09125
        evaluation.Outcome.Rps.ShouldBe(0.09125, Tolerance);
        evaluation.Outcome.Brier.ShouldBe(0.245, Tolerance);
        evaluation.Outcome.LogLoss.ShouldBe(-Math.Log(0.6), Tolerance);
        evaluation.Outcome.Hit.ShouldBeTrue();
        evaluation.Score.ShouldBe(new PredictedScoreResult(ExactScore: true, GoalDifference: true));
    }

    [Fact]
    public void EvaluateMyPrediction_VerdyAway_UsesVerdyPerspective()
    {
        var match = Make.ScheduledMatch(_opponent, _verdy).WithId(MatchIdValue);
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));
        // ホームから見ると 1-2。ヴェルディから見ると 2-1 の勝ち
        match.RecordResult(Make.ScoreOf(1, 2)).ShouldSucceed();

        var evaluation = Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final,match, _verdy).ShouldSucceed();

        evaluation.Outcome.Rps.ShouldBe(0.09125, Tolerance);
        evaluation.Outcome.Hit.ShouldBeTrue();
        evaluation.Score.ShouldBe(new PredictedScoreResult(ExactScore: true, GoalDifference: true));
    }

    [Fact]
    public void EvaluateMyPrediction_ZeroZeroDrawPredictedAndPlayed_IsHitAndExactScore()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Draw, Make.TeamScoreOf(0, 0));
        match.RecordResult(Make.ScoreOf(0, 0)).ShouldSucceed();

        var evaluation = Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final,match, _verdy).ShouldSucceed();

        // 20 / 60 / 20 で、結果が引き分け: RPS = ½ ×｛(0.2 − 0)² + (0.8 − 1)²｝ = 0.04
        evaluation.Outcome.Rps.ShouldBe(0.04, Tolerance);
        evaluation.Outcome.Brier.ShouldBe(0.24, Tolerance);
        evaluation.Outcome.LogLoss.ShouldBe(-Math.Log(0.6), Tolerance);
        evaluation.Outcome.Hit.ShouldBeTrue();
        evaluation.Score.ShouldBe(new PredictedScoreResult(ExactScore: true, GoalDifference: true));
    }

    [Fact]
    public void EvaluateMyPrediction_TiedPercentages_HitUsesChoice()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(1, 0), Make.PercentagesOf(40, 40, 20));
        match.RecordResult(Make.ScoreOf(1, 1)).ShouldSucceed();

        var evaluation = Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final,match, _verdy).ShouldSucceed();

        // 引き分けも 40% で並んでいるが、3択では勝ちを選んだので的中ではない
        evaluation.Outcome.Hit.ShouldBeFalse();
        evaluation.Outcome.Rps.ShouldBe(0.1, Tolerance);
        evaluation.Score.ShouldBe(new PredictedScoreResult(ExactScore: false, GoalDifference: false));
    }

    [Fact]
    public void EvaluateMyPrediction_SameGoalDifference_IsNotExactButGoalDifference()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));
        match.RecordResult(Make.ScoreOf(3, 2)).ShouldSucceed();

        Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final,match, _verdy).ShouldSucceed()
            .Score.ShouldBe(new PredictedScoreResult(ExactScore: false, GoalDifference: true));
    }

    [Fact]
    public void EvaluateMyPrediction_MatchNotFinished_Fails()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));

        Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final,match, _verdy).ShouldFailWith(EvaluationErrors.MatchNotFinished);
    }

    [Fact]
    public void EvaluateMyPrediction_TeamNotInMatch_Fails()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));
        match.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final,match, _otherTeam).ShouldFailWith(EvaluationErrors.NotVerdyMatch);
    }

    [Fact]
    public void EvaluateMyPrediction_DifferentMatch_Throws()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));
        var otherMatch = Make.ScheduledMatch(_verdy, _opponent).WithId(MatchIdValue + 1);
        otherMatch.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        Should.Throw<ArgumentException>(() => Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final,otherMatch, _verdy)).ParamName.ShouldBe("match");
    }

    // ---- 自分の予想の版（見る前と最後）と、今のキックオフより前か（3-2b-3。脅威モデルの T10） ----

    [Fact]
    public void EvaluateMyPrediction_NotRevealed_BothVersionsUseCurrentPrediction()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));
        match.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        var before = Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.BeforeModelReveal, match, _verdy).ShouldSucceed();
        var final = Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final, match, _verdy).ShouldSucceed();

        before.ShouldBe(final);
        prediction.SnapshotAtModelReveal.ShouldBeNull(); // 読むだけで、写しを作らない
    }

    [Fact]
    public void EvaluateMyPrediction_ChangedAfterReveal_BeforeUsesSnapshotAndFinalUsesCurrent()
    {
        // 見せる前は 勝ち 2-1（60/25/15）、見たあとに 引き分け 1-1（30/40/30）に変えた。結果は 2-1
        var match = VerdyHomeMatch();
        var clock = new FakeTimeProvider(match.Kickoff.Utc.AddHours(-2));
        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromMinutes(10));
        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), Make.PercentagesOf(30, 40, 30), clock).ShouldSucceed();
        match.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        var before = Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.BeforeModelReveal, match, _verdy).ShouldSucceed();
        var final = Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final, match, _verdy).ShouldSucceed();

        before.Outcome.Hit.ShouldBeTrue();
        before.Outcome.Rps.ShouldBe(0.09125, Tolerance);
        before.Score.ShouldBe(new PredictedScoreResult(ExactScore: true, GoalDifference: true));
        final.Outcome.Hit.ShouldBeFalse();
        final.Outcome.Rps.ShouldBe(0.5 * ((0.3 - 1) * (0.3 - 1) + (0.7 - 1) * (0.7 - 1)), Tolerance);
        final.Score.ShouldBe(new PredictedScoreResult(ExactScore: false, GoalDifference: false));
    }

    [Theory]
    [InlineData(MyPredictionVersion.Final, -1, true)]
    [InlineData(MyPredictionVersion.Final, 0, false)]
    [InlineData(MyPredictionVersion.Final, 1, false)]
    [InlineData(MyPredictionVersion.BeforeModelReveal, -1, true)]
    [InlineData(MyPredictionVersion.BeforeModelReveal, 0, false)]
    [InlineData(MyPredictionVersion.BeforeModelReveal, 1, false)]
    public void EvaluateMyPrediction_NotRevealedChangedAroundCurrentKickoff_UsedOnlyIfBefore(MyPredictionVersion version, int kickoffTicksFromChange, bool used)
    {
        // キックオフが取り込みで早まり、最後に変えた日時のちょうど前後になった（入れた日時は、どの場合もキックオフより前）。
        // まだ見せていないので、見る前の版も今の予想（最後に変えた日時）で確かめる
        var match = VerdyHomeMatch();
        var clock = new FakeTimeProvider(match.Kickoff.Utc.AddHours(-2));
        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromHours(1));
        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();
        MoveKickoffAndFinish(match, prediction.UpdatedAt.AddTicks(-kickoffTicksFromChange));

        var result = Evaluator.EvaluateMyPrediction(prediction, version, match, _verdy);

        Evaluator.IsBeforeKickoff(prediction, version, match).ShouldBe(used);
        result.IsSuccess.ShouldBe(used);
        if (!used)
        {
            result.ShouldFailWith(EvaluationErrors.PredictionNotBeforeKickoff);
        }
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void EvaluateMyPrediction_BeforeRevealUsesSnapshotTimeAgainstCurrentKickoff(int kickoffTicksFromSnapshot, bool used)
    {
        // 2時間前に入れ、1時間半前に変え、1時間15分前に見せて、1時間前にまた変えた。写しの中身の日時（1時間半前）のちょうど前後に
        // キックオフが早まった。入れた日時はどの場合もキックオフより前で、最後の予想（見たあとに変えた）は、どの場合も使わない
        var match = VerdyHomeMatch();
        var clock = new FakeTimeProvider(match.Kickoff.Utc.AddHours(-2));
        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromMinutes(30));
        prediction.Change(match, TeamOutcome.Loss, Make.TeamScoreOf(0, 1), null, clock).ShouldSucceed();
        clock.Advance(TimeSpan.FromMinutes(15));
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromMinutes(15));
        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();
        var snapshotTime = prediction.SnapshotAtModelReveal.ShouldNotBeNull().UpdatedAt;
        snapshotTime.ShouldBe(match.Kickoff.Utc.AddMinutes(-90));
        MoveKickoffAndFinish(match, snapshotTime.AddTicks(-kickoffTicksFromSnapshot));

        Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.BeforeModelReveal, match).ShouldBe(used);
        Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.Final, match).ShouldBeFalse();
        Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.BeforeModelReveal, match, _verdy).IsSuccess.ShouldBe(used);
        Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final, match, _verdy).ShouldFailWith(EvaluationErrors.PredictionNotBeforeKickoff);
    }

    [Theory]
    [InlineData(MyPredictionVersion.BeforeModelReveal, -1, true)]
    [InlineData(MyPredictionVersion.BeforeModelReveal, 0, false)]
    [InlineData(MyPredictionVersion.BeforeModelReveal, 1, false)]
    [InlineData(MyPredictionVersion.Final, -1, true)]
    [InlineData(MyPredictionVersion.Final, 0, false)]
    [InlineData(MyPredictionVersion.Final, 1, false)]
    public void EvaluateMyPrediction_EnteredAroundCurrentKickoff_UsedOnlyIfBefore(MyPredictionVersion version, int kickoffTicksFromEntered, bool used)
    {
        // 入れた日時だけがキックオフの前後になる形（時計が戻ったときや、DB から読み戻した値に効く守り）:
        // キックオフの1分前に入れ、そのあと1時間前の時計で中身を変えたので、最後に変えた日時は入れた日時より前
        var match = VerdyHomeMatch();
        var prediction = MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, new FakeTimeProvider(match.Kickoff.Utc.AddMinutes(-1)))
            .ShouldSucceed();
        prediction.Change(match, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, new FakeTimeProvider(match.Kickoff.Utc.AddHours(-1))).ShouldSucceed();
        MoveKickoffAndFinish(match, prediction.EnteredAt.AddTicks(-kickoffTicksFromEntered));

        Evaluator.IsBeforeKickoff(prediction, version, match).ShouldBe(used);
        Evaluator.EvaluateMyPrediction(prediction, version, match, _verdy).IsSuccess.ShouldBe(used);
    }

    [Fact]
    public void IsBeforeKickoff_MatchNotFinished_JudgesOnlyByTime()
    {
        // 試合が終わっているかは見ない（書き出しは、終わった試合を先に選ぶ）。キックオフが入れた日時まで早まると、どちらの版も使わない
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));

        Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.BeforeModelReveal, match).ShouldBeTrue();
        Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.Final, match).ShouldBeTrue();

        match.Reschedule(KickoffTime.From(prediction.EnteredAt)).ShouldSucceed();

        match.Status.ShouldBe(MatchStatus.Scheduled);
        Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.BeforeModelReveal, match).ShouldBeFalse();
        Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.Final, match).ShouldBeFalse();
    }

    [Fact]
    public void IsBeforeKickoff_DifferentMatch_Throws()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));
        var otherMatch = Make.ScheduledMatch(_verdy, _opponent).WithId(MatchIdValue + 1);

        Should.Throw<ArgumentException>(() => Evaluator.IsBeforeKickoff(prediction, MyPredictionVersion.Final, otherMatch)).ParamName.ShouldBe("match");
    }

    [Fact]
    public void IsBeforeKickoff_UndefinedVersion_Throws()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));

        Should.Throw<ArgumentOutOfRangeException>(() => Evaluator.IsBeforeKickoff(prediction, (MyPredictionVersion)99, match))
            .ParamName.ShouldBe("version");
    }

    [Fact]
    public void EvaluateMyPrediction_UndefinedVersion_Throws()
    {
        var match = VerdyHomeMatch();
        var prediction = Predict(match, TeamOutcome.Win, Make.TeamScoreOf(2, 1));
        match.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        Should.Throw<ArgumentOutOfRangeException>(() => Evaluator.EvaluateMyPrediction(prediction, (MyPredictionVersion)99, match, _verdy))
            .ParamName.ShouldBe("version");
    }

    // ---- モデルの予想（3-2b-3） ----

    [Fact]
    public void EvaluateModel_Forecast_SameAsProbabilitiesAndMostLikelyScore()
    {
        var (scenario, forecast) = ScenarioForecast();
        scenario.Target.RecordResult(Make.ScoreOf(0, 1)).ShouldSucceed();

        Evaluator.EvaluateModel(forecast, scenario.Target).ShouldSucceed()
            .ShouldBe(Evaluator.EvaluateModel(forecast.Outcomes, forecast.MostLikelyScore, scenario.Target).ShouldSucceed());
    }

    [Fact]
    public void EvaluateModel_BurnInForecast_Fails()
    {
        // 2025年の試合だけで作った予想は、Elo を 2025年から計算したので、慣らしのシーズンの予想
        var scenario = ForecastScenario.Create();
        var history = scenario.History.Where(m => m.Season == Make.SeasonOf("2025")).ToList();
        var forecast = MatchForecaster.Create(scenario.Target, history, ForecastScenario.Model(), BeforeTargetKickoff()).ShouldSucceed();
        scenario.Target.RecordResult(Make.ScoreOf(0, 1)).ShouldSucceed();

        Evaluator.EvaluateModel(forecast, scenario.Target).ShouldFailWith(EvaluationErrors.BurnInForecast);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void EvaluateModel_ForecastCreatedAroundCurrentKickoff_UsedOnlyIfBefore(int kickoffTicksFromCreated, bool used)
    {
        var (scenario, forecast) = ScenarioForecast();
        MoveKickoffAndFinish(scenario.Target, forecast.CreatedAt.AddTicks(-kickoffTicksFromCreated));

        var result = Evaluator.EvaluateModel(forecast, scenario.Target);

        result.IsSuccess.ShouldBe(used);
        if (!used)
        {
            result.ShouldFailWith(EvaluationErrors.ForecastNotBeforeKickoff);
        }
    }

    [Fact]
    public void EvaluateModel_ForecastOfAnotherMatch_Throws()
    {
        var (scenario, forecast) = ScenarioForecast();
        var other = scenario.Later[0];
        other.RecordResult(Make.ScoreOf(1, 0)).ShouldSucceed();

        Should.Throw<ArgumentException>(() => Evaluator.EvaluateModel(forecast, other)).ParamName.ShouldBe("match");
    }

    // ---- モデルとベースライン ----

    [Fact]
    public void EvaluateModel_UsesHomePerspectiveAndMostLikelyScore()
    {
        var match = VerdyHomeMatch();
        match.RecordResult(Make.ScoreOf(1, 1)).ShouldSucceed();

        var evaluation = Evaluator.EvaluateModel(Probabilities(0.5, 0.3, 0.2), Make.ScoreOf(1, 0), match).ShouldSucceed();

        evaluation.Outcome.Rps.ShouldBe(0.145, Tolerance);
        evaluation.Outcome.Brier.ShouldBe(0.78, Tolerance);
        evaluation.Outcome.Hit.ShouldBeFalse();
        evaluation.Score.ShouldBe(new PredictedScoreResult(ExactScore: false, GoalDifference: false));
    }

    [Fact]
    public void EvaluateModel_MatchNotFinished_Fails() =>
        Evaluator.EvaluateModel(Probabilities(0.5, 0.3, 0.2), Make.ScoreOf(1, 0), VerdyHomeMatch())
            .ShouldFailWith(EvaluationErrors.MatchNotFinished);

    [Fact]
    public void EvaluateBaseline_HasNoScoreResult()
    {
        var match = VerdyHomeMatch();
        match.RecordResult(Make.ScoreOf(2, 0)).ShouldSucceed();

        var evaluation = Evaluator.EvaluateBaseline(Baselines.Uniform, match).ShouldSucceed();

        evaluation.Outcome.Rps.ShouldBe(5.0 / 18, Tolerance);
        evaluation.Score.ShouldBeNull();
    }

    [Fact]
    public void EvaluateBaseline_MatchNotFinished_Fails() =>
        Evaluator.EvaluateBaseline(Baselines.Uniform, VerdyHomeMatch()).ShouldFailWith(EvaluationErrors.MatchNotFinished);

    // ---- テスト用の補助 ----

    private static Match VerdyHomeMatch() => Make.ScheduledMatch(_verdy, _opponent).WithId(MatchIdValue);

    // キックオフの1時間前に予想を入れる
    private static MyPrediction Predict(Match match, TeamOutcome choice, TeamScore score, OutcomePercentages? percentages = null) =>
        MyPrediction.Create(match, _verdy, choice, score, percentages, new FakeTimeProvider(match.Kickoff.Utc.AddHours(-1))).ShouldSucceed();

    private static MatchOutcomeProbabilities Probabilities(double homeWin, double draw, double awayWin) =>
        MatchOutcomeProbabilities.Create(homeWin, draw, awayWin).ShouldSucceed();

    // キックオフの日時を決め直して（取り込みで早まった）、結果を記録する
    private static void MoveKickoffAndFinish(Match match, DateTimeOffset kickoff)
    {
        match.Reschedule(KickoffTime.From(kickoff)).ShouldSucceed();
        match.RecordResult(Make.ScoreOf(1, 1)).ShouldSucceed();
    }

    // ForecastScenario の予想（2024年から Elo を計算したので、慣らしのシーズンの予想ではない）。キックオフの1日前に作る
    private static (ForecastScenario Scenario, Forecast Forecast) ScenarioForecast()
    {
        var scenario = ForecastScenario.Create();
        return (scenario, MatchForecaster.Create(scenario.Target, scenario.History, ForecastScenario.Model(), BeforeTargetKickoff()).ShouldSucceed());
    }

    private static FakeTimeProvider BeforeTargetKickoff() => new(ForecastScenario.TargetKickoff.AddDays(-1));
}
