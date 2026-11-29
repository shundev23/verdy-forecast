using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Application.Ports;

/// <summary>自分の予想の保存と取得（MyPredictions）。1試合に1つ。</summary>
public interface IMyPredictionRepository
{
    Task<MyPrediction?> FindByMatchAsync(MatchId matchId, CancellationToken cancellationToken);

    /// <summary>予想を足す。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(MyPrediction prediction, CancellationToken cancellationToken);

    /// <summary>
    /// 予想を消す。消してよいか（試合が予定の状態で、キックオフより前で、モデルの予想をまだ見せていないか）は、
    /// 呼ぶ前に <see cref="MyPrediction.CheckCanDelete"/> で確かめる。
    /// 保存は <see cref="IUnitOfWork"/>。
    /// </summary>
    Task RemoveAsync(MyPrediction prediction, CancellationToken cancellationToken);
}
