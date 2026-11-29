using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// 監査ログの1件に、値やメモの本文を入れられないこと（脅威モデルの T14。security.md の A08）。
/// 変わった項目は列挙型だけで持つ。項目を足すときは、値や文字列を入れないことを確かめてから、このテストを直す。
/// </summary>
public class AuditEntryTests
{
    [Fact]
    public void AuditEntry_HasOnlyTimeTargetMatchActionAndItems()
    {
        var members = typeof(AuditEntry).GetProperties().Select(property => (property.Name, property.PropertyType))
            .Concat(typeof(AuditEntry).GetFields().Select(field => (field.Name, field.FieldType)))
            .OrderBy(member => member.Name, StringComparer.Ordinal);

        Assert.Equal(
            [
                ("Action", typeof(AuditAction)),
                ("ChangedItems", typeof(IReadOnlyList<AuditItem>)),
                ("MatchId", typeof(MatchId)),
                ("OccurredAt", typeof(DateTimeOffset)),
                ("Target", typeof(AuditTarget)),
            ],
            members);
    }

    [Fact]
    public void AuditEntry_IsSealed() =>
        // 派生させて項目を足せないようにする
        Assert.True(typeof(AuditEntry).IsSealed);
}
