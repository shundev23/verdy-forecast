using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Tests.TestSupport;

/// <summary>監査ログの1件の確認（AuditEntry は一覧を持つので、record の比較では比べられない）。</summary>
internal static class AuditAssertions
{
    public static void ShouldBe(
        this AuditEntry entry,
        DateTimeOffset occurredAt,
        AuditTarget target,
        MatchId matchId,
        AuditAction action,
        params AuditItem[] changedItems)
    {
        entry.OccurredAt.ShouldBe(occurredAt);
        entry.Target.ShouldBe(target);
        entry.MatchId.ShouldBe(matchId);
        entry.Action.ShouldBe(action);
        entry.ChangedItems.ShouldBe(changedItems);
    }
}
