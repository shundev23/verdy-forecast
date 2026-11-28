using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.ArchitectureTests;

/// <summary>
/// キューのメッセージに、個人のデータ（予想、採点、メモ）を入れない（脅威モデルの T23。スキルの architecture.md「試合後の処理の流れ」）。
/// メッセージの型は Application にある。Application.Tests にテストのパッケージを入れたあと（3-2 以降）に移すときは、脅威モデルの T23 も直す。
/// </summary>
public class QueueMessageTests
{
    [Fact]
    public void MatchEventMessage_HasOnlyIdsTypeAndTime()
    {
        var members = typeof(MatchEventMessage).GetProperties().Select(property => (property.Name, property.PropertyType))
            .Concat(typeof(MatchEventMessage).GetFields().Select(field => (field.Name, field.FieldType)))
            .OrderBy(member => member.Name, StringComparer.Ordinal);

        Assert.Equal(
            [("MatchId", typeof(MatchId)), ("MessageId", typeof(Guid)), ("OccurredAt", typeof(DateTimeOffset)), ("Type", typeof(MatchEventType))],
            members);
    }
}
