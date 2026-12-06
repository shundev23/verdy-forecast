using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Reviews;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// 試合後のレビューの保存と取得（3-1 のポートの約束）。レビューは、子の表（出場の記録、採点、MVP、戦術タグ、スタッツ）と一緒に読む。
/// 検索と一覧は、同じユースケースで足した保存前のレビューも返す。取り出したレビューの変更は、DbContext の変更の追跡で、IUnitOfWork の保存に入る。
/// レビューは消さない。
/// </summary>
internal sealed class MatchReviewRepository(VerdyForecastDbContext db) : IMatchReviewRepository
{
    // 変更の追跡の中（足したもの、前に読んだもの）を先に見て、なければ子の表と一緒に DB から読む。DbSet.Find は使わない
    // （追跡していないレビューを、子の表なしで読むため）
    public async Task<MatchReview?> FindByMatchAsync(MatchId matchId, CancellationToken cancellationToken) =>
        db.MatchReviews.Local.FirstOrDefault(r => r.MatchId == matchId)
            ?? await WithChildren().SingleOrDefaultAsync(r => r.MatchId == matchId, cancellationToken);

    // 追跡していない試合の分だけを、子の表と一緒に DB から読み込んでから、変更の追跡の中（足したものを含む）から、指定の試合のものを返す。
    // 追跡しているレビューを読み直さないのは、読み直すと、読んだあとにほかの保存が足した子の表の行が、Domain のメソッドを通らずにレビューに入るため
    public async Task<IReadOnlyList<MatchReview>> ListByMatchesAsync(IReadOnlyCollection<MatchId> matchIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(matchIds);
        if (matchIds.Count == 0)
        {
            return [];
        }

        var ids = matchIds.ToHashSet();
        MatchId[] untracked = [.. ids.Except(db.MatchReviews.Local.Select(r => r.MatchId))];
        if (untracked.Length > 0)
        {
            await WithChildren().Where(r => untracked.Contains(r.MatchId)).LoadAsync(cancellationToken);
        }

        return [.. db.MatchReviews.Local.Where(r => ids.Contains(r.MatchId))];
    }

    public async Task AddAsync(MatchReview review, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(review);
        await db.MatchReviews.AddAsync(review, cancellationToken);
    }

    // 子の表は、表ごとの問い合わせで読む（1つの問い合わせにすると、出場 × 採点 × タグの行数になるため）。問い合わせの間にほかの保存が入ると、
    // まれに子の表どうしが食い違う（READ_COMMITTED_SNAPSHOT でも、写しは問い合わせごとのため）。受け入れる（作業指示書の「4-1b-2 で決めたこと」）
    private IQueryable<MatchReview> WithChildren() =>
        db.MatchReviews
            .Include(r => r.Appearances)
            .Include(r => r.Ratings)
            .Include(r => r.Mvp)
            .Include(r => r.Tags)
            .Include(r => r.Stats)
            .AsSplitQuery();
}
