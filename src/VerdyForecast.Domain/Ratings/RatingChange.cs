using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Domain.Ratings;

/// <summary>1チームのレーティングの、試合の前と後。</summary>
public sealed record TeamRatingChange(TeamId TeamId, double Before, double After);

/// <summary>
/// 1試合を反映したときの変化。TeamRatings に「いつ時点の値か」と一緒に保存する材料。
/// 試合前の値（Before）は、その試合より前の試合だけから計算した値。ただし、保存する値は計算し直したときのデータで計算するので、
/// あとから取り込んだ結果や、スコアの訂正も入る。予想に実際に使った値は、予想（Forecast）に保存した値を見る。
/// </summary>
public sealed record RatingChange(MatchId MatchId, KickoffTime Kickoff, TeamRatingChange Home, TeamRatingChange Away);
