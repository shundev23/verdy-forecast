using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Common;

/// <summary>
/// ヴェルディのチームの見つけ方。チームの ID は DB で決まるので、試合結果の取得元での ID で見つける。
/// 値は設定で持つ（秘密情報ではない）。
/// </summary>
/// <param name="TeamExternalId">ヴェルディの、試合結果の取得元での ID。</param>
public sealed record VerdyTeamSettings(ExternalId TeamExternalId);

internal static class VerdyTeamLookup
{
    /// <summary>ヴェルディのチームの ID。まだ取り込んでいなければ null。</summary>
    public static async Task<TeamId?> FindVerdyTeamIdAsync(this ITeamRepository teams, VerdyTeamSettings settings, CancellationToken cancellationToken)
    {
        var team = await teams.FindByExternalIdAsync(settings.TeamExternalId, cancellationToken);
        return team?.Id;
    }
}
