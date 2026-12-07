using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>
/// 試合ごとのレーティングの変化（TeamRatings。Domain の RatingChange を写したもの）。モデルのバージョンと試合の組が主キーで、
/// 計算し直すたびに、そのバージョンの行をすべて置き換える。Elo の値は丸めずに float（53ビット）で持つ。
/// </summary>
internal sealed class TeamRatingRow
{
    public required Name ModelVersionName { get; init; }

    public required MatchId MatchId { get; init; }

    /// <summary>
    /// 反映したときの試合のキックオフ（RatingChange の値。計算し直した値とそのまま比べるので、Matches のキックオフとは別に持つ）。
    /// </summary>
    public required KickoffTime Kickoff { get; init; }

    public required TeamId HomeTeamId { get; init; }

    public required double HomeBefore { get; init; }

    public required double HomeAfter { get; init; }

    public required TeamId AwayTeamId { get; init; }

    public required double AwayBefore { get; init; }

    public required double AwayAfter { get; init; }
}
