using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// 自分の予想の保存と取得（3-1 のポートの約束）。検索は、同じユースケースで足した保存前の予想も返し、消した（保存前の）予想は返さない。
/// 取り出した予想の変更は、DbContext の変更の追跡で、IUnitOfWork の保存に入る。
/// </summary>
internal sealed class MyPredictionRepository(VerdyForecastDbContext db) : IMyPredictionRepository
{
    // 変更の追跡の中（足したもの、前に読んだもの）を先に見てから、DB を読む。消した予想は、変更の追跡の中にも、
    // DB の問い合わせの結果（同じインスタンスになる）にも残るので、状態を見て除く
    public async Task<MyPrediction?> FindByMatchAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        var prediction = await db.MyPredictions.FindAsync([matchId], cancellationToken);
        return prediction is not null && db.Entry(prediction).State != EntityState.Deleted ? prediction : null;
    }

    // 指定の試合の分を DB から読み込んでから、変更の追跡の中（足したものを含み、消したものを含まない）から、指定の試合のものを返す
    public async Task<IReadOnlyList<MyPrediction>> ListByMatchesAsync(IReadOnlyCollection<MatchId> matchIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(matchIds);
        if (matchIds.Count == 0)
        {
            return [];
        }

        MatchId[] ids = [.. matchIds.Distinct()];
        await db.MyPredictions.Where(p => ids.Contains(p.MatchId)).LoadAsync(cancellationToken);
        return [.. db.MyPredictions.Local.Where(p => ids.Contains(p.MatchId))];
    }

    public async Task AddAsync(MyPrediction prediction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prediction);
        await db.MyPredictions.AddAsync(prediction, cancellationToken);
    }

    public Task RemoveAsync(MyPrediction prediction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prediction);
        db.MyPredictions.Remove(prediction);
        return Task.CompletedTask;
    }
}
