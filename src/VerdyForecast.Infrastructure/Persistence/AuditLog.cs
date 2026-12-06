using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence;

/// <summary>
/// 予想とレビューの変更の記録（AuditLogs と AuditLogItems。security.md の A08、脅威モデルの T14）。記録は、その変更と一緒に
/// IUnitOfWork の保存で入る（変更の保存が失敗したら、記録も残らない）。読むポートはない。
/// </summary>
internal sealed class AuditLog(VerdyForecastDbContext db) : IAuditLog
{
    public async Task AddAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(entry.ChangedItems);

        await db.AuditLogs.AddAsync(
            new AuditLogRow
            {
                OccurredAt = entry.OccurredAt,
                Target = entry.Target,
                MatchId = entry.MatchId,
                Action = entry.Action,

                // 項目は主キーの一部なので、重なりを除く（今のユースケースは重ねないが、ポートの型は重なりを許すため）
                Items = [.. entry.ChangedItems.Distinct().Select(item => new AuditLogItemRow { Item = item })],
            },
            cancellationToken);
    }
}
