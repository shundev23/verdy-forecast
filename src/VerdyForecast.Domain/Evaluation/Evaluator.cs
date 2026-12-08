using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Domain.Evaluation;

/// <summary>自分の予想の、どの版を答え合わせするか（作業指示書の 3-2b で決めたこと。見る前と最後の両方で行う）。</summary>
public enum MyPredictionVersion
{
    /// <summary>モデルの予想を見る前のもの（見せたときの写し。まだ見せていなければ、今の予想）</summary>
    BeforeModelReveal,

    /// <summary>最後のもの（今の予想）</summary>
    Final,
}

/// <summary>終わった試合1つの答え合わせ（評価手順書 9章）。</summary>
public static class Evaluator
{
    /// <summary>
    /// 自分の予想の、指定した版を、ヴェルディから見た向きで答え合わせする（作業指示書 3-2b-3）。
    /// 版の中身は、見る前なら見せたときの写し（まだ見せていなければ今の予想）、最後なら今の予想。
    /// 使うのは、<see cref="IsBeforeKickoff"/> の版だけ。使えないときは <see cref="EvaluationErrors.PredictionNotBeforeKickoff"/>。
    /// 確率は、予想と一緒に保存した「評価に使う確率」（％がなければ D8 のルールで直した値）を使う。的中は、3択で選んだ結果が起きたかで判定する。
    /// </summary>
    public static Result<PredictionEvaluation> EvaluateMyPrediction(MyPrediction prediction, MyPredictionVersion version, Match match, TeamId verdyTeamId)
    {
        ArgumentNullException.ThrowIfNull(prediction);
        ArgumentNullException.ThrowIfNull(match);
        if (prediction.MatchId != match.Id)
        {
            throw new ArgumentException("この予想とは別の試合です。", nameof(match));
        }

        var content = ContentOf(prediction, version);
        if (match.Score is null)
        {
            return Result.Failure<PredictionEvaluation>(EvaluationErrors.MatchNotFinished);
        }

        var verdySide = match.SideOf(verdyTeamId);
        if (verdySide is null)
        {
            return Result.Failure<PredictionEvaluation>(EvaluationErrors.NotVerdyMatch);
        }

        if (!IsBeforeKickoff(prediction, version, match))
        {
            return Result.Failure<PredictionEvaluation>(EvaluationErrors.PredictionNotBeforeKickoff);
        }

        var actual = match.Score.Outcome.ToTeamOutcome(verdySide.Value);
        var outcome = ForecastMetrics.ForTeam(content.EvaluationPercentages.ToProbabilities(), actual)
            with { Hit = content.Choice == actual };
        var score = ForecastMetrics.CompareScores(content.PredictedScore, match.Score.ToTeamScore(verdySide.Value));
        return Result.Success(new PredictionEvaluation(outcome, score));
    }

    /// <summary>
    /// 自分の予想の、指定した版が、今のキックオフより前のものか。入れた日時と、その版の中身にした日時が、どちらも今のキックオフより前のときだけ true
    /// （キックオフの日時は、取り込みであとから早まることがあるため。脅威モデルの T10、評価手順書 9.4）。答え合わせ（<see cref="EvaluateMyPrediction"/>）と、
    /// 学習用のスナップショットの書き出し（作業指示書 4-2b）は、この判定で使う版を選ぶ。試合が終わっているかは見ない。
    /// </summary>
    public static bool IsBeforeKickoff(MyPrediction prediction, MyPredictionVersion version, Match match)
    {
        ArgumentNullException.ThrowIfNull(prediction);
        ArgumentNullException.ThrowIfNull(match);
        if (prediction.MatchId != match.Id)
        {
            throw new ArgumentException("この予想とは別の試合です。", nameof(match));
        }

        var content = ContentOf(prediction, version);
        return prediction.EnteredAt < match.Kickoff.Utc && content.UpdatedAt < match.Kickoff.Utc;
    }

    /// <summary>
    /// モデルの予想を、ホームから見た向きで答え合わせする（作業指示書 3-2b-3）。予想スコアは、分布でいちばん確率の高いスコア。
    /// 使うのは、作った日時が今のキックオフより前で、Elo の慣らしのシーズンの予想でないときだけ
    /// （<see cref="EvaluationErrors.ForecastNotBeforeKickoff"/>、<see cref="EvaluationErrors.BurnInForecast"/>）。
    /// </summary>
    public static Result<PredictionEvaluation> EvaluateModel(Forecast forecast, Match match)
    {
        ArgumentNullException.ThrowIfNull(forecast);
        ArgumentNullException.ThrowIfNull(match);

        // 別の試合の予想なら、IsBurnInFor が例外を出す
        if (forecast.IsBurnInFor(match))
        {
            return Result.Failure<PredictionEvaluation>(EvaluationErrors.BurnInForecast);
        }

        if (forecast.CreatedAt >= match.Kickoff.Utc)
        {
            return Result.Failure<PredictionEvaluation>(EvaluationErrors.ForecastNotBeforeKickoff);
        }

        return EvaluateModel(forecast.Outcomes, forecast.MostLikelyScore, match);
    }

    /// <summary>モデルの予想を、ホームから見た向きで答え合わせする。予想スコアは、分布でいちばん確率の高いスコア。</summary>
    public static Result<PredictionEvaluation> EvaluateModel(MatchOutcomeProbabilities probabilities, Score predictedScore, Match match)
    {
        ArgumentNullException.ThrowIfNull(probabilities);
        ArgumentNullException.ThrowIfNull(predictedScore);
        ArgumentNullException.ThrowIfNull(match);
        if (match.Score is null)
        {
            return Result.Failure<PredictionEvaluation>(EvaluationErrors.MatchNotFinished);
        }

        return Result.Success(new PredictionEvaluation(
            ForecastMetrics.ForMatch(probabilities, match.Score.Outcome),
            ForecastMetrics.CompareScores(predictedScore, match.Score)));
    }

    /// <summary>ベースライン（評価手順書 9.2）を答え合わせする。予想スコアはないので、Score は null。</summary>
    public static Result<PredictionEvaluation> EvaluateBaseline(MatchOutcomeProbabilities probabilities, Match match)
    {
        ArgumentNullException.ThrowIfNull(probabilities);
        ArgumentNullException.ThrowIfNull(match);
        if (match.Score is null)
        {
            return Result.Failure<PredictionEvaluation>(EvaluationErrors.MatchNotFinished);
        }

        return Result.Success(new PredictionEvaluation(ForecastMetrics.ForMatch(probabilities, match.Score.Outcome), Score: null));
    }

    // 版の中身（3択、予想スコア、評価に使う確率、その中身にした日時）
    private static (TeamOutcome Choice, TeamScore PredictedScore, OutcomePercentages EvaluationPercentages, DateTimeOffset UpdatedAt) ContentOf(
        MyPrediction prediction,
        MyPredictionVersion version)
    {
        Guard.Defined(version);
        if (version == MyPredictionVersion.BeforeModelReveal && prediction.SnapshotAtModelReveal is { } snapshot)
        {
            return (snapshot.Choice, snapshot.PredictedScore, snapshot.EvaluationPercentages, snapshot.UpdatedAt);
        }

        return (prediction.Choice, prediction.PredictedScore, prediction.EvaluationPercentages, prediction.UpdatedAt);
    }
}
