using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Ports;

/// <summary>何の予想の答え合わせか。</summary>
public enum EvaluationSubject
{
    /// <summary>モデルの予想（キックオフより前に作った最後のもの）</summary>
    Model,

    /// <summary>自分の予想</summary>
    MyPrediction,

    /// <summary>ベースライン: いつも 1/3 ずつ（評価手順書 9.2）</summary>
    UniformBaseline,

    /// <summary>ベースライン: 前のシーズンまでのリーグ平均の頻度（評価手順書 9.2）</summary>
    LeagueFrequencyBaseline,
}

/// <summary>1試合の、1つの予想の答え合わせの結果。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Subject">何の予想か。</param>
/// <param name="ModelVersionName">モデルの予想のときは、使ったモデルのバージョン。それ以外は null。</param>
/// <param name="Evaluation">評価指標と、予想スコアの一致。</param>
public sealed record MatchEvaluation(MatchId MatchId, EvaluationSubject Subject, Name? ModelVersionName, PredictionEvaluation Evaluation);

/// <summary>試合ごとの答え合わせの結果の保存と取得（Evaluations）。</summary>
public interface IEvaluationRepository
{
    /// <summary>すべての結果（成績のまとめ）。</summary>
    Task<IReadOnlyList<MatchEvaluation>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// その試合の結果を、答え合わせし直した結果ですべて置き換える（スコアの訂正などで、やり直すことがあるため）。
    /// evaluations は、どれも matchId の試合のもの（違う試合のものがあれば、プログラムの誤りとして例外）。保存は <see cref="IUnitOfWork"/>。
    /// </summary>
    Task ReplaceForMatchAsync(MatchId matchId, IReadOnlyList<MatchEvaluation> evaluations, CancellationToken cancellationToken);
}
