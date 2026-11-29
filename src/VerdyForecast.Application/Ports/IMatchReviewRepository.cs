using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Reviews;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 試合後のレビュー（出場の記録、採点、MVP、戦術タグ、メモ、スタッツ）の保存と取得
/// （PlayerAppearances、PlayerRatings、MatchReviews、ReviewTags、MatchStats）。1試合に1つ。
/// </summary>
public interface IMatchReviewRepository
{
    Task<MatchReview?> FindByMatchAsync(MatchId matchId, CancellationToken cancellationToken);

    /// <summary>レビューを足す。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(MatchReview review, CancellationToken cancellationToken);
}
