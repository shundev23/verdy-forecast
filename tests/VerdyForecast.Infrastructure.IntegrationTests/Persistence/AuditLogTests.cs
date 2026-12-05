using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>監査ログ（AuditLogs と AuditLogItems）。記録は、IUnitOfWork の保存で、その変更と一緒に入る（脅威モデルの T14）。</summary>
public class AuditLogTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static readonly DateTimeOffset _occurredAt = TestData.BeforeKickoff;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Added_IsSavedWithItsItemsBySaveChanges()
    {
        var (matchId, _) = await TestData.SaveScheduledMatchAsync(database);
        await using (var scope = database.CreateScope())
        {
            await AuditLogPort(scope).AddAsync(
                new AuditEntry(_occurredAt, AuditTarget.MatchReview, matchId, AuditAction.Changed, [AuditItem.Memo, AuditItem.Stats, AuditItem.Mvp]),
                Ct);

            // 保存するまでは入らない
            await using (var other = database.CreateScope())
            {
                (await RowsAsync(other, matchId)).ShouldBeEmpty();
            }

            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var reading = database.CreateScope();
        var row = (await RowsAsync(reading, matchId)).ShouldHaveSingleItem();
        (row.OccurredAt, row.Target, row.Action).ShouldBe((_occurredAt, AuditTarget.MatchReview, AuditAction.Changed));
        row.Items.ShouldBe([AuditItem.Memo, AuditItem.Stats, AuditItem.Mvp], ignoreOrder: true);
    }

    [Fact]
    public async Task RepeatedItems_AreSavedOnce()
    {
        // 項目は主キーの一部なので、ポートの型が許す重なりで保存全体が止まらないように、重なりを除く
        var (matchId, _) = await TestData.SaveScheduledMatchAsync(database);
        await using (var scope = database.CreateScope())
        {
            await AuditLogPort(scope).AddAsync(
                new AuditEntry(_occurredAt, AuditTarget.MyPrediction, matchId, AuditAction.Created, [AuditItem.Choice, AuditItem.Choice, AuditItem.PredictedScore]),
                Ct);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var reading = database.CreateScope();
        (await RowsAsync(reading, matchId)).ShouldHaveSingleItem().Items.ShouldBe([AuditItem.Choice, AuditItem.PredictedScore], ignoreOrder: true);
    }

    [Fact]
    public async Task TwoEntriesInOneSave_AreTwoRows()
    {
        var (matchId, _) = await TestData.SaveScheduledMatchAsync(database);
        await using (var scope = database.CreateScope())
        {
            var auditLog = AuditLogPort(scope);
            await auditLog.AddAsync(new AuditEntry(_occurredAt, AuditTarget.MyPrediction, matchId, AuditAction.Created, [AuditItem.Choice]), Ct);
            await auditLog.AddAsync(new AuditEntry(_occurredAt.AddTicks(1), AuditTarget.MyPrediction, matchId, AuditAction.Deleted, [AuditItem.Choice]), Ct);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var reading = database.CreateScope();
        (await RowsAsync(reading, matchId)).Select(row => (row.OccurredAt, row.Action))
            .ShouldBe([(_occurredAt, AuditAction.Created), (_occurredAt.AddTicks(1), AuditAction.Deleted)], ignoreOrder: true);
    }

    private static IAuditLog AuditLogPort(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IAuditLog>();

    private static async Task<List<SavedRow>> RowsAsync(AsyncServiceScope scope, MatchId matchId) =>
        await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().AuditLogs
            .AsNoTracking()
            .Where(row => row.MatchId == matchId)
            .Select(row => new SavedRow(row.OccurredAt, row.Target, row.Action, row.Items.Select(item => item.Item).ToList()))
            .ToListAsync(Ct);

    private sealed record SavedRow(DateTimeOffset OccurredAt, AuditTarget Target, AuditAction Action, List<AuditItem> Items);
}
