using VerdyForecast.Domain.Players;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// ヴェルディの選手名簿の保存と取得（Players）。登録と変更は画面 S6 のユースケース（3-2e）。選手は消さない（在籍中でなくする）。
/// 取り出した選手の変更は、<see cref="IUnitOfWork"/> で保存する。
/// </summary>
public interface IPlayerRepository
{
    /// <summary>名簿の全員（在籍中でない選手も含む。過去の試合の出場の記録や採点で使うため）。</summary>
    Task<IReadOnlyList<Player>> ListAsync(CancellationToken cancellationToken);

    /// <summary>その選手（いなければ null）。</summary>
    Task<Player?> FindAsync(PlayerId id, CancellationToken cancellationToken);

    /// <summary>選手を足す。足したときに ID が決まる。保存は <see cref="IUnitOfWork"/>。</summary>
    Task AddAsync(Player player, CancellationToken cancellationToken);
}
