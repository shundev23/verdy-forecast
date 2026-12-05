using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Players;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// 選手名簿の保存と取得（3-1 のポートの約束）。足したときに ID が決まり（HiLo）、検索は同じユースケースで足した保存前の選手も返す。
/// 取り出した選手の変更は、DbContext の変更の追跡で、IUnitOfWork の保存に入る。選手は消さない（在籍中でなくする）。
/// </summary>
internal sealed class PlayerRepository(VerdyForecastDbContext db) : IPlayerRepository
{
    // DB の選手を読み込んでから、変更の追跡の中（足したものを含む）を返す
    public async Task<IReadOnlyList<Player>> ListAsync(CancellationToken cancellationToken)
    {
        await db.Players.LoadAsync(cancellationToken);
        return [.. db.Players.Local];
    }

    // 変更の追跡の中（足したもの）を先に見る
    public async Task<Player?> FindAsync(PlayerId id, CancellationToken cancellationToken) =>
        await db.Players.FindAsync([id], cancellationToken);

    public async Task AddAsync(Player player, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Id != default)
        {
            throw new ArgumentException("ID の決まった選手は足せません（足すのは新しい選手だけ）。", nameof(player));
        }

        // HiLo の採番は、ここで（必要なら DB からまとめて取って）ID を入れる
        await db.Players.AddAsync(player, cancellationToken);
    }
}
