using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Reviews;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 試合後のレビュー（出場の記録、採点、MVP、戦術タグ、メモ、スタッツ）の保存と取得
/// （MatchReviews、PlayerAppearances、PlayerRatings、MatchMvps、ReviewTags、MatchStats）。1試合に1つ。
/// </summary>
public interface IMatchReviewRepository
{
    Task<MatchReview?> FindByMatchAsync(MatchId matchId, CancellationToken cancellationToken);

    /// <summary>
    /// 指定した試合のレビュー（レビューのない試合のものは入らない。並びの順は決めない。試合の指定が空なら空を返す）。
    /// 画面 S5 の試合一覧で、1シーズン分を試合ごとではなく、まとめて読むため（作業指示書 3-2d）。
    /// </summary>
    Task<IReadOnlyList<MatchReview>> ListByMatchesAsync(IReadOnlyCollection<MatchId> matchIds, CancellationToken cancellationToken);

    /// <summary>レビューを足す。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(MatchReview review, CancellationToken cancellationToken);
}
