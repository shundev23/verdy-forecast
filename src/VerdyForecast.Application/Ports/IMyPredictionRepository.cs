using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Application.Ports;

/// <summary>自分の予想の保存と取得（MyPredictions）。1試合に1つ。</summary>
public interface IMyPredictionRepository
{
    Task<MyPrediction?> FindByMatchAsync(MatchId matchId, CancellationToken cancellationToken);

    /// <summary>
    /// 指定した試合の予想（予想のない試合のものは入らない。並びの順は決めない。試合の指定が空なら空を返す）。
    /// 画面 S5 の試合一覧で、1シーズン分を試合ごとではなく、まとめて読むため（作業指示書 3-2d）。
    /// </summary>
    Task<IReadOnlyList<MyPrediction>> ListByMatchesAsync(IReadOnlyCollection<MatchId> matchIds, CancellationToken cancellationToken);

    /// <summary>予想を足す。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(MyPrediction prediction, CancellationToken cancellationToken);

    /// <summary>
    /// 予想を消す。消してよいか（試合が予定の状態で、キックオフより前で、モデルの予想をまだ見せていないか）は、
    /// 呼ぶ前に <see cref="MyPrediction.CheckCanDelete"/> で確かめる。
    /// 保存は <see cref="IUnitOfWork"/>。
    /// </summary>
    Task RemoveAsync(MyPrediction prediction, CancellationToken cancellationToken);
}
