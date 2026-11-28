using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// 試合の保存と取得（Matches）。足したときに ID が決まり、検索は同じユースケースで足した保存前のものも返す（<see cref="IUnitOfWork"/>）。
/// </summary>
public interface IMatchRepository
{
    Task<Match?> FindAsync(MatchId id, CancellationToken cancellationToken);

    /// <summary>取得元の ID で探す（試合結果の取り込み）。</summary>
    Task<Match?> FindByExternalIdAsync(ExternalId externalId, CancellationToken cancellationToken);

    /// <summary>
    /// すべての試合（予定の試合も含む）。J1 の数シーズン分なので、まとめて読んでユースケースで選ぶ
    /// （次の試合、モデルの予想の材料、Elo の計算し直し、直近の成績、相手との対戦成績、取得元を差し替えたときの結びつけ）。
    /// </summary>
    Task<IReadOnlyList<Match>> ListAsync(CancellationToken cancellationToken);

    /// <summary>新しい試合を足す（取り込んだ取得元の ID と一緒に）。ID は足したときに決まる。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(Match match, ExternalId externalId, CancellationToken cancellationToken);

    /// <summary>
    /// 取り込み済みの試合に、別の取得元での ID を足す（取得元を差し替えたとき。同じ試合は、シーズン、キックオフ、両チームで見つける）。
    /// 保存は <see cref="IUnitOfWork"/>。
    /// </summary>
    Task AddExternalIdAsync(MatchId id, ExternalId externalId, CancellationToken cancellationToken);
}
