using VerdyForecast.Domain.Players;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// ヴェルディの選手名簿の取得（Players）。名簿の登録と変更（画面 S6）のメソッドは、3-2e でそのユースケースを作るときに足す。
/// </summary>
public interface IPlayerRepository
{
    /// <summary>名簿の全員（在籍中でない選手も含む。過去の試合の出場の記録や採点で使うため）。</summary>
    Task<IReadOnlyList<Player>> ListAsync(CancellationToken cancellationToken);
}
