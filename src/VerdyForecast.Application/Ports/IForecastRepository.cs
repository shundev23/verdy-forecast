using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// モデルの予想の保存と取得（Forecasts）。1試合に、作り直した分だけいくつも持つ。
/// 試合前の Elo と期待得点は double のまま（丸めずに）保存する。予想を作り直すときに、読み戻した値と比べて、同じなら足さないため
/// （丸めると、同じ材料でも毎回違うとみなして、同じ予想が増える）。
/// </summary>
public interface IForecastRepository
{
    /// <summary>
    /// その試合の予想すべて（作った日時の順。同じ日時なら足した順）。画面に出すものと答え合わせに使うものは、
    /// キックオフより前に作った最後の予想（選ぶのはユースケース）。
    /// </summary>
    Task<IReadOnlyList<Forecast>> ListByMatchAsync(MatchId matchId, CancellationToken cancellationToken);

    /// <summary>予想を足す。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(Forecast forecast, CancellationToken cancellationToken);
}
