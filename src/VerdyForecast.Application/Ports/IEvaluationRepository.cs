using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 試合ごとの答え合わせの結果の保存と取得（Evaluations。1行の型と対象は Domain の <see cref="MatchEvaluation"/> と <see cref="EvaluationSubject"/>）。
/// 1つの試合の1つの対象につき1行。評価指標（RPS、Brier スコア、対数損失）は double のまま（丸めずに）保存し、
/// 使った予想の作った日時と材料の時点も、予想と同じ細かさで保存する。答え合わせし直したときに、読み戻した結果と比べて、
/// 同じなら置き換えないため（丸めると、毎回違うとみなして置き換える）。
/// </summary>
public interface IEvaluationRepository
{
    /// <summary>すべての結果（答え合わせし直すときの比べる相手と、成績のまとめ）。並びの順は決めない（使う側が試合と対象で比べる）。</summary>
    Task<IReadOnlyList<MatchEvaluation>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// その試合の結果を、答え合わせし直した結果ですべて置き換える（空なら、その試合の結果を消す）。
    /// evaluations は、どれも matchId の試合のもの（違う試合のものがあれば、プログラムの誤りとして例外）。保存は <see cref="IUnitOfWork"/>。
    /// </summary>
    Task ReplaceForMatchAsync(MatchId matchId, IReadOnlyList<MatchEvaluation> evaluations, CancellationToken cancellationToken);
}
