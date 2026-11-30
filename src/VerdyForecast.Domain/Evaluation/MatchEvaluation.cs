using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Domain.Evaluation;

/// <summary>何の予想の答え合わせか（Evaluations の対象。DB には番号ではなく名前で保存する。作業指示書 4-1）。</summary>
public enum EvaluationSubject
{
    /// <summary>モデルの予想（作った日時が今のキックオフより前の、最後のもの。Elo の慣らしのシーズンの予想は使わない）</summary>
    Model,

    /// <summary>自分の予想の、モデルの予想を見る前のもの（見せたときの写し。見せていなければ、最後の予想と同じ）</summary>
    MyPredictionBeforeReveal,

    /// <summary>自分の予想の、最後のもの</summary>
    MyPredictionFinal,

    /// <summary>ベースライン: いつも 1/3 ずつ（評価手順書 9.2）</summary>
    UniformBaseline,

    /// <summary>ベースライン: 前のシーズンまでのリーグ平均の頻度（評価手順書 9.2）</summary>
    LeagueFrequencyBaseline,
}

/// <summary>答え合わせに使ったモデルの予想（評価手順書 9.4 で、使った予想そのものを確かめられるように残す）。</summary>
/// <param name="ModelVersionName">予想に使ったモデルのバージョン。</param>
/// <param name="CreatedAt">予想を作った日時（UTC）。</param>
/// <param name="DataAsOf">材料に使ったデータの時点（UTC）。</param>
public sealed record UsedForecast(Name ModelVersionName, DateTimeOffset CreatedAt, DateTimeOffset DataAsOf);

/// <summary>
/// 1試合の、1つの対象の答え合わせの結果（Evaluations の1行。作るのは <see cref="VerdyMatchEvaluation"/>）。
/// Forecast は、モデルの行にだけあり、ほかの行では null。
/// </summary>
/// <param name="MatchId">試合。</param>
/// <param name="Subject">何の予想か。</param>
/// <param name="Evaluation">評価指標と、予想スコアの一致（ベースラインは予想スコアがないので null）。</param>
/// <param name="Forecast">使ったモデルの予想（モデルの行だけ）。</param>
public sealed record MatchEvaluation(MatchId MatchId, EvaluationSubject Subject, PredictionEvaluation Evaluation, UsedForecast? Forecast);
