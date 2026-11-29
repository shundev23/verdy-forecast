using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 試合ごとのレーティングの変化の保存と取得（TeamRatings）。モデルのバージョンごとに持つ。
/// 計算の手順は、モデルの予想（MatchForecaster）と同じ（Domain の <see cref="EloReplay"/>。違う手順で計算すると、予想に使った値と食い違うため）。
/// ただし、保存する値は計算し直したときのデータで計算するので、あとから取り込んだ結果や訂正が入って、予想に保存した Elo と違うことがある。
/// Elo の値は double のまま保存する（計算し直した値と比べて、同じなら置き換えないため）。
/// </summary>
public interface ITeamRatingRepository
{
    /// <summary>
    /// そのバージョンの記録すべて（反映した順。試合のキックオフの順で、同じなら試合の ID の順）。計算し直した値と比べて、置き換えるかを決める。
    /// </summary>
    Task<IReadOnlyList<RatingChange>> ListAsync(Name modelVersionName, CancellationToken cancellationToken);

    /// <summary>
    /// そのバージョンの記録を、計算し直した結果ですべて置き換える（Elo は毎回最初から計算し直すため）。保存は <see cref="IUnitOfWork"/>。
    /// </summary>
    Task ReplaceAllAsync(Name modelVersionName, IReadOnlyList<RatingChange> changes, CancellationToken cancellationToken);
}
