using Microsoft.Data.SqlClient;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// AuditLogs と AuditLogItems の DB の制約（マイグレーションで作るもの）。列挙の列は、定義された名前だけ。記録は試合に、項目は記録に結び付く。
/// 行はテストから SQL で直接入れる（ConstraintTests と同じ）。
/// </summary>
public class AuditLogConstraintTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task ValidRows_AreAccepted()
    {
        var auditLogId = await InsertAuditLogAsync(await NewMatchAsync(), "MyPrediction", "Created");

        await InsertItemAsync(auditLogId, "Choice");
        await InsertItemAsync(auditLogId, "Stats");
    }

    [Theory]
    [InlineData("", "Created")]
    [InlineData("myPrediction", "Created")]
    [InlineData("Matches", "Created")]
    [InlineData("MatchReview", "")]
    [InlineData("MatchReview", "created")]
    [InlineData("MatchReview", "Removed")]
    [InlineData("MatchReview", "0")]
    public async Task AuditLog_NotDefinedName_IsRejected(string target, string action)
    {
        var matchId = await NewMatchAsync();

        (await RawSql.RejectedAsync(() => InsertAuditLogAsync(matchId, target, action))).ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public async Task AuditLog_MissingMatch_IsRejected() =>
        (await RawSql.RejectedAsync(() => InsertAuditLogAsync(new MatchId(int.MaxValue), "MatchReview", "Changed"))).ShouldBe(RawSql.ConstraintViolation);

    [Theory]
    [InlineData("")]
    [InlineData("memo")]
    [InlineData("MemoText")]
    public async Task Item_NotDefinedName_IsRejected(string item)
    {
        var auditLogId = await InsertAuditLogAsync(await NewMatchAsync(), "MatchReview", "Changed");

        (await RawSql.RejectedAsync(() => InsertItemAsync(auditLogId, item))).ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public async Task Item_MissingAuditLog_IsRejected() =>
        (await RawSql.RejectedAsync(() => InsertItemAsync(long.MaxValue, "Memo"))).ShouldBe(RawSql.ConstraintViolation);

    private async Task<MatchId> NewMatchAsync() => (await TestData.SaveScheduledMatchAsync(database)).MatchId;

    // 記録を入れて、DB が決めた ID を返す
    private async Task<long> InsertAuditLogAsync(MatchId matchId, string target, string action)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand(
            "INSERT INTO AuditLogs (OccurredAt, Target, MatchId, Action) OUTPUT INSERTED.Id VALUES (@occurredAt, @target, @matchId, @action)",
            connection);
        command.Parameters.AddRange(
        [
            new SqlParameter("@occurredAt", TestData.BeforeKickoff),
            new SqlParameter("@target", target),
            new SqlParameter("@matchId", matchId.Value),
            new SqlParameter("@action", action),
        ]);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private Task InsertItemAsync(long auditLogId, string item) =>
        RawSql.InsertAsync(database, "AuditLogItems", new Dictionary<string, object?> { ["AuditLogId"] = auditLogId, ["Item"] = item });
}
