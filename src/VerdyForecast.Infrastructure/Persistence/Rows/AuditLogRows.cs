using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>
/// 監査ログの1件（AuditLogs。security.md の A08、脅威モデルの T14）。足すだけで、変えない。値やメモの本文を入れる列はない。
/// </summary>
internal sealed class AuditLogRow
{
    /// <summary>足した順の番号（DB が決める）。</summary>
    public long Id { get; init; }

    /// <summary>変更した日時（UTC）。</summary>
    public required DateTimeOffset OccurredAt { get; init; }

    public required AuditTarget Target { get; init; }

    public required MatchId MatchId { get; init; }

    public required AuditAction Action { get; init; }

    /// <summary>変わった項目（重なりは除いてある）。</summary>
    public required List<AuditLogItemRow> Items { get; init; }
}

/// <summary>監査ログの、変わった項目（AuditLogItems）。項目の名前だけで、値は入れない。</summary>
internal sealed class AuditLogItemRow
{
    public long AuditLogId { get; init; }

    public required AuditItem Item { get; init; }
}
