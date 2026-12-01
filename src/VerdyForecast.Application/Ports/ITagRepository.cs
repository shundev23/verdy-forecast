using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 戦術タグのマスタの保存と取得（Tags）。作成と変更は画面 S6 のユースケース（3-2e）。タグは消さない（使用中でなくする）。
/// 取り出したタグの変更は、<see cref="IUnitOfWork"/> で保存する。
/// </summary>
public interface ITagRepository
{
    /// <summary>マスタの全部（使用中でないタグも含む。過去のレビューに残っているため）。</summary>
    Task<IReadOnlyList<Tag>> ListAsync(CancellationToken cancellationToken);

    /// <summary>そのタグ（なければ null）。</summary>
    Task<Tag?> FindAsync(TagId id, CancellationToken cancellationToken);

    /// <summary>タグを足す。足したときに ID が決まる。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(Tag tag, CancellationToken cancellationToken);
}
