using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// チームの保存と取得（Teams）。足したときに ID が決まり、検索は同じユースケースで足した保存前のものも返す（<see cref="IUnitOfWork"/>）。
/// </summary>
public interface ITeamRepository
{
    /// <summary>ID で探す（次の試合の相手の名前など）。</summary>
    Task<Team?> FindAsync(TeamId id, CancellationToken cancellationToken);

    /// <summary>
    /// 取得元の ID で探す（試合結果の取り込みと、ヴェルディのチームを見つけるとき。ヴェルディの取得元での ID は設定で持つ）。
    /// </summary>
    Task<Team?> FindByExternalIdAsync(ExternalId externalId, CancellationToken cancellationToken);

    /// <summary>すべてのチーム（取得元を差し替えたときに、名前で同じチームを見つけて結びつける）。</summary>
    Task<IReadOnlyList<Team>> ListAsync(CancellationToken cancellationToken);

    /// <summary>新しいチームを足す（取り込んだ取得元の ID と一緒に）。ID は足したときに決まる。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(Team team, ExternalId externalId, CancellationToken cancellationToken);

    /// <summary>取り込み済みのチームに、別の取得元での ID を足す（取得元を差し替えたとき）。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddExternalIdAsync(TeamId id, ExternalId externalId, CancellationToken cancellationToken);
}
