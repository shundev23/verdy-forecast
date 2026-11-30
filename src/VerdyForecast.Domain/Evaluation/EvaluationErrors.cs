using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Evaluation;

/// <summary>答え合わせ（評価指標）に関する失敗。</summary>
public static class EvaluationErrors
{
    public static readonly DomainError MatchNotFinished = new("evaluation.matchNotFinished", "終わっていない試合は、答え合わせができません。");

    public static readonly DomainError NotVerdyMatch = new("evaluation.notVerdyMatch", "ヴェルディが出ない試合です。");

    public static readonly DomainError NoPastResults = new("evaluation.noPastResults", "リーグ平均の頻度を出すには、過去の試合の結果が1件以上必要です。");

    public static readonly DomainError NoEvaluations = new("evaluation.noEvaluations", "平均を出すには、答え合わせの結果が1件以上必要です。");

    /// <summary>入れた日時か、その中身にした日時が、今のキックオフ以降（脅威モデルの T10。評価手順書 9.4）。答え合わせに使わない。</summary>
    public static readonly DomainError PredictionNotBeforeKickoff = new("evaluation.predictionNotBeforeKickoff", "キックオフより前に入れた予想ではないので、答え合わせに使いません。");

    /// <summary>作った日時が、今のキックオフ以降（データリーケージの防止。T19）。答え合わせに使わない。</summary>
    public static readonly DomainError ForecastNotBeforeKickoff = new("evaluation.forecastNotBeforeKickoff", "キックオフより前に作ったモデルの予想ではないので、答え合わせに使いません。");

    /// <summary>Elo の慣らしのシーズンの予想（作業指示書 D4）。モデルの評価に使わない。</summary>
    public static readonly DomainError BurnInForecast = new("evaluation.burnInForecast", "Elo の慣らしのシーズンの予想なので、モデルの評価に使いません。");
}
