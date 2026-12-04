using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// 試合の保存と取得（3-1 のポートの約束）。足したときに ID が決まり（HiLo）、検索は同じユースケースで足した保存前のものも返す。
/// 取り出した試合の変更（日時、状態、結果）は、DbContext の変更の追跡で、IUnitOfWork の保存に入る。
/// </summary>
internal sealed class MatchRepository(VerdyForecastDbContext db) : IMatchRepository
{
    // 変更の追跡の中（足したもの）を先に見る
    public async Task<Match?> FindAsync(MatchId id, CancellationToken cancellationToken) =>
        await db.Matches.FindAsync([id], cancellationToken);

    public async Task<Match?> FindByExternalIdAsync(ExternalId externalId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(externalId);

        // 同じユースケースで足した取得元の ID（保存前）は、DB にはまだないので、変更の追跡の中を見る
        var tracked = db.MatchExternalIds.Local.FirstOrDefault(r => r.Source == externalId.Source && r.Value == externalId.Value);
        if (tracked is not null)
        {
            return await FindAsync(tracked.MatchId, cancellationToken);
        }

        // 取得元の ID の表と本体をつないで、1回で読む（追跡つきなので、読んであった試合は同じインスタンスで返る）
        return await db.MatchExternalIds
            .Where(r => r.Source == externalId.Source && r.Value == externalId.Value)
            .Join(db.Matches, r => r.MatchId, m => m.Id, (_, match) => match)
            .SingleOrDefaultAsync(cancellationToken);
    }

    // DB の試合を読み込んでから、変更の追跡の中（足したものを含み、消したものを含まない）を返す
    public async Task<IReadOnlyList<Match>> ListAsync(CancellationToken cancellationToken)
    {
        await db.Matches.LoadAsync(cancellationToken);
        return [.. db.Matches.Local];
    }

    public async Task AddAsync(Match match, ExternalId externalId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(externalId);
        if (match.Id != default)
        {
            throw new ArgumentException("ID の決まった試合は足せません（足すのは新しい試合だけ）。", nameof(match));
        }

        // HiLo の採番は、ここで（必要なら DB からまとめて取って）ID を入れる
        await db.Matches.AddAsync(match, cancellationToken);
        await AddExternalIdAsync(match.Id, externalId, cancellationToken);
    }

    public async Task AddExternalIdAsync(MatchId id, ExternalId externalId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(externalId);
        await db.MatchExternalIds.AddAsync(
            new MatchExternalIdRow { Source = externalId.Source, Value = externalId.Value, MatchId = id },
            cancellationToken);
    }
}
