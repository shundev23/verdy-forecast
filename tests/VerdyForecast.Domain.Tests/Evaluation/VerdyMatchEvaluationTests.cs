using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Evaluation;

/// <summary>
/// ヴェルディの試合の答え合わせの組み立て（どの対象の行を作るか。3-2b-3）。
/// 日程は ForecastScenario で、チーム1をヴェルディとする。答え合わせする試合は、2025年3月15日のチーム1 対 チーム3（ID 13）。
/// </summary>
public class VerdyMatchEvaluationTests
{
    private static readonly TeamId _verdy = ForecastScenario.Team1;

    [Fact]
    public void TargetsOf_FinishedVerdyMatchesInKickoffOrder()
    {
        // チーム1の終わった試合: 2024年の ID 1、4、5 と、2025年の ID 7、10（予定の試合と、ほかのチームの試合は入らない）。
        // 日程を逆の順で渡しても、キックオフの順に並べる
        var scenario = ForecastScenario.Create();

        VerdyMatchEvaluation.TargetsOf(Enumerable.Reverse(scenario.History), _verdy).Select(m => m.Id.Value).ShouldBe([1, 4, 5, 7, 10]);
    }

    [Fact]
    public void TargetsOf_SameKickoff_InMatchIdOrder()
    {
        // 日程を逆の順で渡しても、同じ日時の試合は ID の順
        var scenario = ForecastScenario.Create();
        scenario.AddFinished("2024", new(2024, 3, 2, 5, 0, 0, TimeSpan.Zero), ForecastScenario.Team5, _verdy, 0, 0);

        VerdyMatchEvaluation.TargetsOf(Enumerable.Reverse(scenario.History), _verdy).Select(m => m.Id.Value).Take(2).ShouldBe([1, 16]);
    }

    [Fact]
    public void Evaluate_AllInputs_ReturnsFiveRowsInSubjectOrder()
    {
        // モデルの予想はキックオフの1時間前に作ったので、材料の時点（3時間前）と作った日時が違う（取り違えたら分かるように）
        var scenario = ForecastScenario.Create();
        var forecast = ForecastAt(scenario, ForecastScenario.TargetKickoff.AddHours(-1));
        forecast.DataAsOf.ShouldNotBe(forecast.CreatedAt);
        var prediction = Predict(scenario.Target, ForecastScenario.TargetKickoff.AddDays(-1));
        scenario.Target.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        var rows = VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [forecast], prediction);

        rows.Select(r => r.Subject).ShouldBe(
        [
            EvaluationSubject.Model,
            EvaluationSubject.MyPredictionBeforeReveal,
            EvaluationSubject.MyPredictionFinal,
            EvaluationSubject.UniformBaseline,
            EvaluationSubject.LeagueFrequencyBaseline,
        ]);
        rows.ShouldAllBe(r => r.MatchId == scenario.Target.Id);
        rows[0].Evaluation.ShouldBe(Evaluator.EvaluateModel(forecast, scenario.Target).ShouldSucceed());
        rows[0].Forecast.ShouldBe(new UsedForecast(forecast.ModelVersionName, forecast.CreatedAt, forecast.DataAsOf));
        rows[1].Evaluation.ShouldBe(Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.BeforeModelReveal, scenario.Target, _verdy).ShouldSucceed());
        rows[2].Evaluation.ShouldBe(Evaluator.EvaluateMyPrediction(prediction, MyPredictionVersion.Final, scenario.Target, _verdy).ShouldSucceed());
        rows[3].Evaluation.ShouldBe(Evaluator.EvaluateBaseline(Baselines.Uniform, scenario.Target).ShouldSucceed());
        var leagueFrequency = Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), scenario.History).ShouldSucceed();
        rows[4].Evaluation.ShouldBe(Evaluator.EvaluateBaseline(leagueFrequency, scenario.Target).ShouldSucceed());
        rows.Skip(1).ShouldAllBe(r => r.Forecast == null);
    }

    [Fact]
    public void Evaluate_TwoForecasts_UsesLatestBeforeKickoff()
    {
        var scenario = ForecastScenario.Create();
        var older = ForecastAt(scenario, ForecastScenario.TargetKickoff.AddDays(-2));
        var newer = ForecastAt(scenario, ForecastScenario.TargetKickoff.AddDays(-1));
        scenario.Target.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        var model = VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [newer, older], null)
            .Single(r => r.Subject == EvaluationSubject.Model);

        model.Forecast.ShouldNotBeNull().CreatedAt.ShouldBe(newer.CreatedAt);
    }

    [Fact]
    public void Evaluate_NoForecast_HasNoModelRow()
    {
        var scenario = ForecastScenario.Create();
        scenario.Target.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [], null)
            .ShouldNotContain(r => r.Subject == EvaluationSubject.Model);
    }

    [Fact]
    public void Evaluate_BurnInForecast_HasNoModelRow()
    {
        // 2025年の試合だけで作った予想（Elo を 2025年から計算した、慣らしのシーズンの予想）
        var scenario = ForecastScenario.Create();
        var history = scenario.History.Where(m => m.Season == Make.SeasonOf("2025")).ToList();
        var burnIn = MatchForecaster.Create(scenario.Target, history, ForecastScenario.Model(), new FakeTimeProvider(ForecastScenario.TargetKickoff.AddDays(-1)))
            .ShouldSucceed();
        scenario.Target.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [burnIn], null)
            .ShouldNotContain(r => r.Subject == EvaluationSubject.Model);
    }

    [Fact]
    public void Evaluate_NoPrediction_HasNoMyPredictionRows()
    {
        var scenario = ForecastScenario.Create();
        scenario.Target.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [], null).Select(r => r.Subject)
            .ShouldBe([EvaluationSubject.UniformBaseline, EvaluationSubject.LeagueFrequencyBaseline]);
    }

    [Fact]
    public void Evaluate_KickoffMovedEarlier_DropsVersionsAndForecastMadeAfterNewKickoff()
    {
        // 2時間前に入れて見せ、1時間前に変えた。予想は30分前に作った。そのあと、キックオフが1時間半早まった
        var scenario = ForecastScenario.Create();
        var kickoff = ForecastScenario.TargetKickoff;
        var clock = new FakeTimeProvider(kickoff.AddHours(-2));
        var prediction = MyPrediction.Create(scenario.Target, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, clock).ShouldSucceed();
        prediction.RecordModelRevealed(clock);
        clock.Advance(TimeSpan.FromHours(1));
        prediction.Change(scenario.Target, TeamOutcome.Draw, Make.TeamScoreOf(1, 1), null, clock).ShouldSucceed();
        var forecast = ForecastAt(scenario, kickoff.AddMinutes(-30));
        scenario.Target.Reschedule(KickoffTime.From(kickoff.AddMinutes(-90))).ShouldSucceed();
        scenario.Target.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        var subjects = VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [forecast], prediction).Select(r => r.Subject);

        subjects.ShouldBe([EvaluationSubject.MyPredictionBeforeReveal, EvaluationSubject.UniformBaseline, EvaluationSubject.LeagueFrequencyBaseline]);
    }

    [Fact]
    public void Evaluate_SuspendedMatch_HasNoRows()
    {
        // 始まってから中断して、日時を決め直してから終わった試合。自分の予想とモデルの予想があっても、どの行も作らない（3-2c）
        var scenario = ForecastScenario.Create();
        var forecast = ForecastAt(scenario, ForecastScenario.TargetKickoff.AddHours(-1));
        var prediction = Predict(scenario.Target, ForecastScenario.TargetKickoff.AddDays(-1));
        SuspendAndFinish(scenario.Target);

        VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [forecast], prediction).ShouldBeEmpty();
    }

    [Fact]
    public void Evaluate_SuspendedMatchWithoutPrediction_HasNoRows()
    {
        // 自分の予想を入れていない中断した試合（答え合わせの段階は、予想がなければ null を渡す）
        var scenario = ForecastScenario.Create();
        var forecast = ForecastAt(scenario, ForecastScenario.TargetKickoff.AddHours(-1));
        SuspendAndFinish(scenario.Target);

        VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [forecast], null).ShouldBeEmpty();
    }

    [Fact]
    public void Evaluate_SuspendedMatch_ForecastOfAnotherMatch_Throws()
    {
        // 中断した試合でも、別の試合の予想が混ざっていたら、プログラムの誤りとして止める
        var scenario = ForecastScenario.Create();
        var forecast = ForecastAt(scenario, ForecastScenario.TargetKickoff.AddDays(-1));
        var suspended = SuspendedFinishedMatchOf(scenario);

        Should.Throw<ArgumentException>(() => VerdyMatchEvaluation.Evaluate(suspended, scenario.History, _verdy, [forecast], null))
            .ParamName.ShouldBe("forecasts");
    }

    [Fact]
    public void Evaluate_SuspendedMatch_PredictionOfAnotherMatch_Throws()
    {
        var scenario = ForecastScenario.Create();
        var prediction = Predict(scenario.Target, ForecastScenario.TargetKickoff.AddDays(-1));
        var suspended = SuspendedFinishedMatchOf(scenario);

        Should.Throw<ArgumentException>(() => VerdyMatchEvaluation.Evaluate(suspended, scenario.History, _verdy, [], prediction))
            .ParamName.ShouldBe("match");
    }

    [Fact]
    public void Evaluate_OldestSeasonMatch_HasNoLeagueFrequencyRow()
    {
        // 2024年の試合（ID 1）。前のシーズンがないので、リーグ平均の頻度は出せない
        var scenario = ForecastScenario.Create();
        var match = scenario.History.Single(m => m.Id == new MatchId(1));

        VerdyMatchEvaluation.Evaluate(match, scenario.History, _verdy, [], null).ShouldHaveSingleItem()
            .Subject.ShouldBe(EvaluationSubject.UniformBaseline);
    }

    [Fact]
    public void Evaluate_UnfinishedMatch_Throws()
    {
        var scenario = ForecastScenario.Create();

        Should.Throw<ArgumentException>(() => VerdyMatchEvaluation.Evaluate(scenario.Target, scenario.History, _verdy, [], null))
            .ParamName.ShouldBe("match");
    }

    [Fact]
    public void Evaluate_NotVerdyMatch_Throws()
    {
        // ID 2 は チーム3 対 チーム5
        var scenario = ForecastScenario.Create();
        var match = scenario.History.Single(m => m.Id == new MatchId(2));

        Should.Throw<ArgumentException>(() => VerdyMatchEvaluation.Evaluate(match, scenario.History, _verdy, [], null))
            .ParamName.ShouldBe("match");
    }

    [Fact]
    public void Evaluate_ForecastOfAnotherMatch_Throws()
    {
        var scenario = ForecastScenario.Create();
        var forecast = ForecastAt(scenario, ForecastScenario.TargetKickoff.AddDays(-1));
        var otherMatch = scenario.History.Single(m => m.Id == new MatchId(10));

        Should.Throw<ArgumentException>(() => VerdyMatchEvaluation.Evaluate(otherMatch, scenario.History, _verdy, [forecast], null))
            .ParamName.ShouldBe("forecasts");
    }

    [Fact]
    public void Evaluate_PredictionOfAnotherMatch_Throws()
    {
        var scenario = ForecastScenario.Create();
        var prediction = Predict(scenario.Target, ForecastScenario.TargetKickoff.AddDays(-1));
        var otherMatch = scenario.History.Single(m => m.Id == new MatchId(10));

        Should.Throw<ArgumentException>(() => VerdyMatchEvaluation.Evaluate(otherMatch, scenario.History, _verdy, [], prediction))
            .ParamName.ShouldBe("match");
    }

    private static Forecast ForecastAt(ForecastScenario scenario, DateTimeOffset createdAt) =>
        MatchForecaster.Create(scenario.Target, scenario.History, ForecastScenario.Model(), new FakeTimeProvider(createdAt)).ShouldSucceed();

    private static MyPrediction Predict(Match match, DateTimeOffset enteredAt) =>
        MyPrediction.Create(match, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, new FakeTimeProvider(enteredAt)).ShouldSucceed();

    // 中断して、1週間後に決め直してから、終わった
    private static void SuspendAndFinish(Match match)
    {
        match.Suspend().ShouldSucceed();
        match.Reschedule(KickoffTime.From(match.Kickoff.Utc.AddDays(7))).ShouldSucceed();
        match.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();
    }

    // 予想の試合（ID 13）とは別の、中断してから終わったヴェルディの試合（ID 50。2025年3月22日のチーム1 対 チーム2）
    private static Match SuspendedFinishedMatchOf(ForecastScenario scenario)
    {
        var match = Match.Schedule(
                Make.SeasonOf("2025"),
                KickoffTime.From(ForecastScenario.TargetKickoff.AddDays(7)),
                _verdy,
                ForecastScenario.Team2)
            .ShouldSucceed()
            .WithId(50);
        SuspendAndFinish(match);
        scenario.History.Add(match);
        return match;
    }
}
