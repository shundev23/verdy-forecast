using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// 戦術タグのマスタの保存と取得（3-1 のポートの約束）。足したときに ID が決まり（HiLo。D9 の最初のリストの ID の後ろから）、
/// 検索は同じユースケースで足した保存前のタグも返す。取り出したタグの変更は、DbContext の変更の追跡で、IUnitOfWork の保存に入る。
/// タグは消さない（使用中でなくする）。
/// </summary>
internal sealed class TagRepository(VerdyForecastDbContext db) : ITagRepository
{
    // DB のタグを読み込んでから、変更の追跡の中（足したものを含む）を返す
    public async Task<IReadOnlyList<Tag>> ListAsync(CancellationToken cancellationToken)
    {
        await db.Tags.LoadAsync(cancellationToken);
        return [.. db.Tags.Local];
    }

    // 変更の追跡の中（足したもの）を先に見る
    public async Task<Tag?> FindAsync(TagId id, CancellationToken cancellationToken) =>
        await db.Tags.FindAsync([id], cancellationToken);

    public async Task AddAsync(Tag tag, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (tag.Id != default)
        {
            throw new ArgumentException("ID の決まったタグは足せません（足すのは新しいタグだけ）。", nameof(tag));
        }

        // HiLo の採番は、ここで（必要なら DB からまとめて取って）ID を入れる
        await db.Tags.AddAsync(tag, cancellationToken);
    }
}
