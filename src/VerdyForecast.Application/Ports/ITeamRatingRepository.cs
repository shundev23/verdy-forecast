using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 試合ごとのレーティングの変化の保存と取得（TeamRatings）。モデルのバージョンごとに持つ。
/// 計算の手順は、モデルの予想（MatchForecaster）と同じにする（違う手順で計算すると、予想に使った値と食い違うため）。
/// </summary>
public interface ITeamRatingRepository
{
    /// <summary>そのバージョンの記録すべて（試合のキックオフの順。計算し直しを飛ばしてよいかを確かめるときなど）。</summary>
    Task<IReadOnlyList<RatingChange>> ListAsync(Name modelVersionName, CancellationToken cancellationToken);

    /// <summary>
    /// そのバージョンの記録を、計算し直した結果ですべて置き換える（Elo は毎回最初から計算し直すため）。保存は <see cref="IUnitOfWork"/>。
    /// </summary>
    Task ReplaceAllAsync(Name modelVersionName, IReadOnlyList<RatingChange> changes, CancellationToken cancellationToken);
}
