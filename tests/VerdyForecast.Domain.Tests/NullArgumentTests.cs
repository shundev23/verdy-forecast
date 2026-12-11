using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests;

/// <summary>
/// null を渡すのはプログラムの誤りなので、引数の null を確かめている公開メソッドは、どれも、どの引数が null だったかを示す
/// ArgumentNullException を出す（NullReferenceException や、黙って null を持ったままにしない）。
/// Domain の中の ArgumentNullException.ThrowIfNull を、ここですべて確かめる（値をまとめるだけの record は対象外）。
/// </summary>
public class NullArgumentTests
{
    private static readonly TeamId _verdy = new(1);
    private static readonly TeamId _opponent = new(2);
    private static readonly PlayerId _player = new(1);

    // キックオフ（2026年11月28日 05:00 UTC）の前日。予想を作ったり変えたりできる時刻
    private static readonly DateTimeOffset _beforeKickoff = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);

    private static readonly (string Method, string ParamName, Action Call)[] _cases =
    [
        // 結果
        ("Result.Failure", "error", () => Result.Failure(null!)),
        ("Result.Failure<T>", "error", () => Result.Failure<int>(null!)),

        // 評価
        ("Baselines.LeagueFrequency", "pastResults", () => Baselines.LeagueFrequency(null!)),
        ("EvaluationSummary.From", "evaluations", () => EvaluationSummary.From(null!)),
        ("Baselines.LeagueFrequencyFor", "season", () => Baselines.LeagueFrequencyFor(null!, [Scheduled()])),
        ("Baselines.LeagueFrequencyFor", "schedule", () => Baselines.LeagueFrequencyFor(Make.SeasonOf(), null!)),
        ("EvaluationReport.Build", "schedule", () => EvaluationReport.Build(null!, _verdy, [])),
        ("EvaluationReport.Build", "evaluations", () => EvaluationReport.Build([], _verdy, null!)),
        ("Evaluator.EvaluateMyPrediction", "prediction", () => Evaluator.EvaluateMyPrediction(null!, MyPredictionVersion.Final, Scheduled(), _verdy)),
        ("Evaluator.EvaluateMyPrediction", "match", () => Evaluator.EvaluateMyPrediction(Prediction(), MyPredictionVersion.Final, null!, _verdy)),
        ("Evaluator.IsBeforeKickoff", "prediction", () => Evaluator.IsBeforeKickoff(null!, MyPredictionVersion.Final, Scheduled())),
        ("Evaluator.IsBeforeKickoff", "match", () => Evaluator.IsBeforeKickoff(Prediction(), MyPredictionVersion.Final, null!)),
        ("Evaluator.EvaluateModel(Forecast)", "forecast", () => Evaluator.EvaluateModel(null!, Scheduled())),
        ("Evaluator.EvaluateModel(Forecast)", "match", () => Evaluator.EvaluateModel(ForecastScenarioForecast(), null!)),
        ("VerdyMatchEvaluation.TargetsOf", "schedule", () => VerdyMatchEvaluation.TargetsOf(null!, _verdy)),
        ("VerdyMatchEvaluation.Evaluate", "match", () => VerdyMatchEvaluation.Evaluate(null!, [], _verdy, [], null)),
        ("VerdyMatchEvaluation.Evaluate", "schedule", () => VerdyMatchEvaluation.Evaluate(Scheduled(), null!, _verdy, [], null)),
        ("VerdyMatchEvaluation.Evaluate", "forecasts", () => VerdyMatchEvaluation.Evaluate(Scheduled(), [], _verdy, null!, null)),
        ("Evaluator.EvaluateModel", "probabilities", () => Evaluator.EvaluateModel(null!, Make.ScoreOf(1, 0), Scheduled())),
        ("Evaluator.EvaluateModel", "predictedScore", () => Evaluator.EvaluateModel(Baselines.Uniform, null!, Scheduled())),
        ("Evaluator.EvaluateModel", "match", () => Evaluator.EvaluateModel(Baselines.Uniform, Make.ScoreOf(1, 0), null!)),
        ("Evaluator.EvaluateBaseline", "probabilities", () => Evaluator.EvaluateBaseline(null!, Scheduled())),
        ("Evaluator.EvaluateBaseline", "match", () => Evaluator.EvaluateBaseline(Baselines.Uniform, null!)),
        ("ForecastMetrics.ForMatch", "probabilities", () => ForecastMetrics.ForMatch(null!, MatchOutcome.HomeWin)),
        ("ForecastMetrics.ForTeam", "probabilities", () => ForecastMetrics.ForTeam(null!, TeamOutcome.Win)),
        ("ForecastMetrics.CompareScores(Score)", "predicted", () => ForecastMetrics.CompareScores(null!, Make.ScoreOf(1, 0))),
        ("ForecastMetrics.CompareScores(Score)", "actual", () => ForecastMetrics.CompareScores(Make.ScoreOf(1, 0), null!)),
        ("ForecastMetrics.CompareScores(TeamScore)", "predicted", () => ForecastMetrics.CompareScores(null!, Make.TeamScoreOf(1, 0))),
        ("ForecastMetrics.CompareScores(TeamScore)", "actual", () => ForecastMetrics.CompareScores(Make.TeamScoreOf(1, 0), null!)),

        // モデルの予想
        ("GoalModelFitter.Fit", "observations", () => GoalModelFitter.Fit(null!, Make.KickoffAt())),
        ("GoalModelFitter.Fit", "dataCutoff", () => GoalModelFitter.Fit([], null!)),
        ("GoalObservation.Create", "kickoff", () => GoalObservation.Create(null!, 1500, 1500, Make.ScoreOf(1, 0))),
        ("GoalObservation.Create", "score", () => GoalObservation.Create(Make.KickoffAt(), 1500, 1500, null!)),
        ("MatchForecaster.Create", "target", () => MatchForecaster.Create(null!, [], ForecastScenario.Model(), Clock())),
        ("MatchForecaster.Create", "history", () => MatchForecaster.Create(Scheduled(), null!, ForecastScenario.Model(), Clock())),
        ("MatchForecaster.Create", "model", () => MatchForecaster.Create(Scheduled(), [], null!, Clock())),
        ("MatchForecaster.Create", "clock", () => MatchForecaster.Create(Scheduled(), [], ForecastScenario.Model(), null!)),
        ("Forecast.LatestBefore", "match", () => Forecast.LatestBefore(null!, [])),
        ("Forecast.LatestBefore", "forecasts", () => Forecast.LatestBefore(Scheduled(), null!)),
        ("Forecast.IsBurnInFor", "match", () => ForecastScenarioForecast().IsBurnInFor(null!)),
        ("ModelVersion.Create", "name", () => ModelVersion.Create(null!, EloSettings.Default, Coefficients(), Make.KickoffAt(), true)),
        ("ModelVersion.Create", "elo", () => ModelVersion.Create(Make.NameOf(), null!, Coefficients(), Make.KickoffAt(), true)),
        ("ModelVersion.Create", "coefficients", () => ModelVersion.Create(Make.NameOf(), EloSettings.Default, null!, Make.KickoffAt(), true)),
        ("ModelVersion.Create", "coefficientsDataCutoff", () => ModelVersion.Create(Make.NameOf(), EloSettings.Default, Coefficients(), null!, true)),
        ("ModelVersion.SelectFor", "kickoff", () => ModelVersion.SelectFor(null!, [])),
        ("ModelVersion.SelectFor", "versions", () => ModelVersion.SelectFor(Make.KickoffAt(), null!)),
        ("ScoreDistribution.FromExpectedGoals", "expectedGoals", () => ScoreDistribution.FromExpectedGoals(null!)),
        ("ScoreDistribution.Restore", "cells", () => ScoreDistribution.Restore(null!)),
        ("Forecast.Restore", "modelVersionName", () => Forecast.Restore(default, null!, _beforeKickoff, _beforeKickoff, 1500, 1500, Goals(), Distribution(), Make.SeasonOf())),
        ("Forecast.Restore", "expectedGoals", () => Forecast.Restore(default, Make.NameOf(), _beforeKickoff, _beforeKickoff, 1500, 1500, null!, Distribution(), Make.SeasonOf())),
        ("Forecast.Restore", "distribution", () => Forecast.Restore(default, Make.NameOf(), _beforeKickoff, _beforeKickoff, 1500, 1500, Goals(), null!, Make.SeasonOf())),
        ("Forecast.Restore", "eloStartSeason", () => Forecast.Restore(default, Make.NameOf(), _beforeKickoff, _beforeKickoff, 1500, 1500, Goals(), Distribution(), null!)),

        // 試合
        ("Match.Schedule", "season", () => Match.Schedule(null!, Make.KickoffAt(), _verdy, _opponent)),
        ("Match.Schedule", "kickoff", () => Match.Schedule(Make.SeasonOf(), null!, _verdy, _opponent)),
        ("Season.Contains", "kickoff", () => Make.SeasonOf().Contains(null!)),
        ("Match.IsOpenForPredictions", "clock", () => Scheduled().IsOpenForPredictions(null!)),
        ("Match.Reschedule", "kickoff", () => Scheduled().Reschedule(null!)),
        ("Match.RecordResult", "score", () => Scheduled().RecordResult(null!)),
        // 日時が決まっていない状態でも（試合を作る前に失敗を返す道でも）、null のシーズンは例外にする
        ("MatchImport.Create", "season", () => MatchImport.Create(null!, _verdy, _opponent, SourceStateWithoutKickoff())),
        ("MatchImport.Create", "source", () => MatchImport.Create(Make.SeasonOf(), _verdy, _opponent, null!)),
        ("MatchImport.Apply", "match", () => MatchImport.Apply(null!, Make.SeasonOf(), _verdy, _opponent, SourceState(), _beforeKickoff)),
        ("MatchImport.Apply", "season", () => MatchImport.Apply(Scheduled(), null!, _verdy, _opponent, SourceState(), _beforeKickoff)),
        ("MatchImport.Apply", "source", () => MatchImport.Apply(Scheduled(), Make.SeasonOf(), _verdy, _opponent, null!, _beforeKickoff)),

        // 選手
        ("Player.Register", "name", () => Player.Register(null!, Make.ShirtNumberOf(10), Position.Forward)),
        ("Player.Register", "shirtNumber", () => Player.Register(Make.NameOf(), null!, Position.Forward)),
        ("Player.Update", "name", () => Make.PlayerOf(1).Update(null!, Make.ShirtNumberOf(10), Position.Forward)),
        ("Player.Update", "shirtNumber", () => Make.PlayerOf(1).Update(Make.NameOf(), null!, Position.Forward)),
        ("RosterRule.IsShirtNumberTaken", "roster", () => RosterRule.IsShirtNumberTaken(null!, null, Make.ShirtNumberOf(10), true)),
        ("RosterRule.IsShirtNumberTaken", "shirtNumber", () => RosterRule.IsShirtNumberTaken([], null, null!, true)),

        // 自分の予想
        ("MyPrediction.Create", "match", () => MyPrediction.Create(null!, _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, Clock())),
        ("MyPrediction.Create", "clock", () => MyPrediction.Create(Scheduled(), _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, null!)),
        ("MyPrediction.Create", "predictedScore", () => MyPrediction.Create(Scheduled(), _verdy, TeamOutcome.Win, null!, null, Clock())),
        ("MyPrediction.Change", "match", () => Prediction().Change(null!, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, Clock())),
        ("MyPrediction.Change", "clock", () => Prediction().Change(Scheduled(), TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, null!)),
        ("MyPrediction.Change", "predictedScore", () => Prediction().Change(Scheduled(), TeamOutcome.Win, null!, null, Clock())),
        ("MyPrediction.CheckCanDelete", "match", () => Prediction().CheckCanDelete(null!, Clock())),
        ("MyPrediction.CheckCanDelete", "clock", () => Prediction().CheckCanDelete(Scheduled(), null!)),
        ("MyPrediction.RecordModelRevealed", "clock", () => Prediction().RecordModelRevealed(null!)),

        // Elo
        ("EloReplay.SeasonsOf", "schedule", () => EloReplay.SeasonsOf(null!)),
        ("EloReplay.Run", "schedule", () => EloReplay.Run(null!, EloSettings.Default, Make.SeasonOf(), _beforeKickoff)),
        ("EloReplay.Run", "elo", () => EloReplay.Run([Scheduled()], null!, Make.SeasonOf(), _beforeKickoff)),
        ("EloReplay.Run", "throughSeason", () => EloReplay.Run([Scheduled()], EloSettings.Default, null!, _beforeKickoff)),
        ("Elo.HomeRatingChange", "score", () => Elo.HomeRatingChange(1500, 1500, null!, EloSettings.Default)),
        ("Elo.HomeRatingChange", "settings", () => Elo.HomeRatingChange(1500, 1500, Make.ScoreOf(1, 0), null!)),
        ("RatingTable.Create", "settings", () => RatingTable.Create(null!)),

        // RatingTable.Restore は internal（テストだけが使う。作業指示書の「4-1c で決めたこと」の①）
        ("RatingTable.Restore", "settings", () => RatingTable.Restore(null!, Make.SeasonOf(), TwoTeamRatings(), null)),
        ("RatingTable.Restore", "season", () => RatingTable.Restore(EloSettings.Default, null!, TwoTeamRatings(), null)),
        ("RatingTable.Restore", "ratings", () => RatingTable.Restore(EloSettings.Default, Make.SeasonOf(), null!, null)),
        ("RatingTable.StartSeason", "season", () => RatingTable.Create(EloSettings.Default).StartSeason(null!, [_verdy, _opponent])),
        ("RatingTable.StartSeason", "teams", () => RatingTable.Create(EloSettings.Default).StartSeason(Make.SeasonOf(), null!)),
        ("RatingTable.Apply", "match", () => RatingTable.Create(EloSettings.Default).Apply(null!)),

        // 試合後のレビュー
        ("MatchReview.RecordAppearance", "appearance", () => Review().RecordAppearance(null!)),
        ("MatchReview.RateFinal", "score", () => Review().RateFinal(_player, null!)),
        ("MatchReview.RecalculateReferenceScores", "match", () => Review().RecalculateReferenceScores(null!, _verdy, [])),
        ("MatchReview.RecalculateReferenceScores", "roster", () => Review().RecalculateReferenceScores(Scheduled(), _verdy, null!)),
        ("MatchReview.UpdateAutomaticMvp", "roster", () => Review().UpdateAutomaticMvp(null!)),
        ("MatchReview.ResetMvpToAutomatic", "roster", () => Review().ResetMvpToAutomatic(null!)),
        ("MatchReview.UpdateMemo", "memo", () => Review().UpdateMemo(null!)),
        ("ReferenceScoreRule.CalculateV1", "appearance", () => ReferenceScoreRule.CalculateV1(null!, Position.Forward, Make.TeamScoreOf(1, 0))),
        ("ReferenceScoreRule.CalculateV1", "verdyScore", () => ReferenceScoreRule.CalculateV1(Make.AppearanceOf(_player), Position.Forward, null!)),
        ("ReviewTagRule.CanAttach", "tag", () => ReviewTagRule.CanAttach(null!, Review())),
        ("MatchStats.Create", "verdy", () => MatchStats.Create(null!, TeamMatchStats.Empty)),
        ("MatchStats.Create", "opponent", () => MatchStats.Create(TeamMatchStats.Empty, null!)),

        // タグとチーム
        ("Tag.Create", "name", () => Tag.Create(null!, TagKind.Good, TagKeywords.None)),
        ("Tag.Create", "keywords", () => Tag.Create(Make.NameOf(), TagKind.Good, null!)),
        ("Tag.Rename", "name", () => NewTag().Rename(null!)),
        ("Tag.ChangeKeywords", "keywords", () => NewTag().ChangeKeywords(null!)),
        ("Tag.IsSuggestedBy", "phrase", () => NewTag().IsSuggestedBy(null!)),
        ("TagKeywords.Create", "values", () => TagKeywords.Create(null!)),
        ("TagKeywords.SameAs", "other", () => TagKeywords.None.SameAs(null!)),
        ("TagNameRule.IsNameTaken", "tags", () => TagNameRule.IsNameTaken(null!, null, Make.NameOf(), TagKind.Good)),
        ("TagNameRule.IsNameTaken", "name", () => TagNameRule.IsNameTaken([], null, null!, TagKind.Good)),
        ("MasterText.HasForbiddenCharacter", "value", () => MasterText.HasForbiddenCharacter(null!)),
        ("Team.Create", "name", () => Team.Create(null!)),
        ("Team.Rename", "name", () => Team.Create(Make.NameOf()).Rename(null!)),
    ];

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var (method, paramName, _) in _cases)
        {
            data.Add(method, paramName);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void PublicMethod_NullArgument_ThrowsWithParameterName(string method, string paramName)
    {
        var call = _cases.Single(c => c.Method == method && c.ParamName == paramName).Call;

        Should.Throw<ArgumentNullException>(call).ParamName.ShouldBe(paramName);
    }

    // 呼ぶたびに新しく作る（ほかのケースの影響を受けないように）。試合の ID は、どれも保存前の 0
    private static Match Scheduled() => Make.ScheduledMatch(_verdy, _opponent);

    private static FakeTimeProvider Clock() => new(_beforeKickoff);

    private static SourceMatchState SourceState() =>
        SourceMatchState.Create(SourceMatchStatus.Scheduled, Make.KickoffAt(), null, _beforeKickoff).ShouldSucceed();

    private static SourceMatchState SourceStateWithoutKickoff() =>
        SourceMatchState.Create(SourceMatchStatus.Postponed, null, null, _beforeKickoff).ShouldSucceed();

    private static MyPrediction Prediction() =>
        MyPrediction.Create(Scheduled(), _verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, Clock()).ShouldSucceed();

    private static MatchReview Review() => MatchReview.Start(Scheduled().Id);

    private static Tag NewTag() => Tag.Create(Make.NameOf(), TagKind.Good, TagKeywords.None);

    private static GoalModelCoefficients Coefficients() => GoalModelCoefficients.Create(0.3, 0.1, 0.12).ShouldSucceed();

    private static ExpectedGoals Goals() => ExpectedGoals.Create(1.5, 1.0).ShouldSucceed();

    private static ScoreDistribution Distribution() => ScoreDistribution.FromExpectedGoals(Goals());

    // 予想の試合のキックオフより前の時計で作る
    private static Forecast ForecastScenarioForecast()
    {
        var scenario = ForecastScenario.Create();
        return MatchForecaster.Create(scenario.Target, scenario.History, ForecastScenario.Model(), new FakeTimeProvider(new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero)))
            .ShouldSucceed();
    }

    private static Dictionary<TeamId, double> TwoTeamRatings() => new() { [_verdy] = 1500, [_opponent] = 1500 };
}
