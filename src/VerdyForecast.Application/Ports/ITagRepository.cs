using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 戦術タグのマスタの取得（Tags）。マスタの登録と変更（画面 S6）のメソッドは、3-2e でそのユースケースを作るときに足す。
/// </summary>
public interface ITagRepository
{
    /// <summary>マスタの全部（使用中でないタグも含む。過去のレビューに残っているため）。</summary>
    Task<IReadOnlyList<Tag>> ListAsync(CancellationToken cancellationToken);
}
