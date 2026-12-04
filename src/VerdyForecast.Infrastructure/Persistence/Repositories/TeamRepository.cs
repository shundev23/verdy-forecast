using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// チームの保存と取得（3-1 のポートの約束）。足したときに ID が決まり（HiLo）、検索は同じユースケースで足した保存前のものも返す。
/// 取り出したチームの変更は、DbContext の変更の追跡で、IUnitOfWork の保存に入る。
/// </summary>
internal sealed class TeamRepository(VerdyForecastDbContext db) : ITeamRepository
{
    // 変更の追跡の中（足したもの）を先に見る
    public async Task<Team?> FindAsync(TeamId id, CancellationToken cancellationToken) =>
        await db.Teams.FindAsync([id], cancellationToken);

    public async Task<Team?> FindByExternalIdAsync(ExternalId externalId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(externalId);

        // 同じユースケースで足した取得元の ID（保存前）は、DB にはまだないので、変更の追跡の中を見る
        var tracked = db.TeamExternalIds.Local.FirstOrDefault(r => r.Source == externalId.Source && r.Value == externalId.Value);
        if (tracked is not null)
        {
            return await FindAsync(tracked.TeamId, cancellationToken);
        }

        // 取得元の ID の表と本体をつないで、1回で読む（追跡つきなので、読んであったチームは同じインスタンスで返る）
        return await db.TeamExternalIds
            .Where(r => r.Source == externalId.Source && r.Value == externalId.Value)
            .Join(db.Teams, r => r.TeamId, t => t.Id, (_, team) => team)
            .SingleOrDefaultAsync(cancellationToken);
    }

    // DB のチームを読み込んでから、変更の追跡の中（足したものを含み、消したものを含まない）を返す
    public async Task<IReadOnlyList<Team>> ListAsync(CancellationToken cancellationToken)
    {
        await db.Teams.LoadAsync(cancellationToken);
        return [.. db.Teams.Local];
    }

    public async Task AddAsync(Team team, ExternalId externalId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(externalId);
        if (team.Id != default)
        {
            throw new ArgumentException("ID の決まったチームは足せません（足すのは新しいチームだけ）。", nameof(team));
        }

        // HiLo の採番は、ここで（必要なら DB からまとめて取って）ID を入れる
        await db.Teams.AddAsync(team, cancellationToken);
        await AddExternalIdAsync(team.Id, externalId, cancellationToken);
    }

    public async Task AddExternalIdAsync(TeamId id, ExternalId externalId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(externalId);
        await db.TeamExternalIds.AddAsync(
            new TeamExternalIdRow { Source = externalId.Source, Value = externalId.Value, TeamId = id },
            cancellationToken);
    }
}
