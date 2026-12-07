using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 処理済みのメッセージの記録が、3-1 のポートの約束を、本物の SQL Server で守るか（脅威モデルの T21）。記録は保存したときだけ「処理済み」になる
/// （保存前の記録を処理済みとすると、保存に失敗したメッセージが、届き直したときに処理されない）。メッセージの ID は、空の ID でもそのまま保存する。
/// 同時の2回の処理は ModelConflictTests（ユースケースでは、PostMatch の DuplicateMessageTests と DuplicateRatingsRecalculatedTests）の側。
/// </summary>
public class ProcessedMessageStoreTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MarkProcessedAsync_IsProcessedOnlyAfterSaving()
    {
        var messageId = Guid.NewGuid();
        var processedAt = TestData.BeforeKickoff;
        await using (var scope = database.CreateScope())
        {
            var store = Store(scope);
            (await store.IsProcessedAsync(messageId, Ct)).ShouldBeFalse();

            await store.MarkProcessedAsync(messageId, processedAt, Ct);

            (await store.IsProcessedAsync(messageId, Ct)).ShouldBeFalse();
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
            (await store.IsProcessedAsync(messageId, Ct)).ShouldBeTrue();
        }

        await using var other = database.CreateScope();
        (await Store(other).IsProcessedAsync(messageId, Ct)).ShouldBeTrue();
        var saved = await other.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().ProcessedMessages
            .AsNoTracking()
            .SingleAsync(row => row.MessageId == messageId, Ct);
        saved.ProcessedAt.ShouldBeExactly(processedAt, "ProcessedAt");
    }

    [Fact]
    public async Task IsProcessedAsync_AnotherMessage_IsFalse()
    {
        await using var scope = database.CreateScope();
        await Store(scope).MarkProcessedAsync(Guid.NewGuid(), TestData.BeforeKickoff, Ct);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);

        (await Store(scope).IsProcessedAsync(Guid.NewGuid(), Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task MarkProcessedAsync_WithTheEmptyId_StoresTheEmptyId()
    {
        // EF Core に ID を作らせない（Guid の主キーは、既定では空の ID を別の ID に変えて保存する。ProcessMatchEvent は空の ID を先に断るが、
        // ポートの約束と偽物の実装は、どの ID もそのまま扱う）。空の ID を入れるのは、このクラスでこのテストだけ
        await using (var scope = database.CreateScope())
        {
            await Store(scope).MarkProcessedAsync(Guid.Empty, TestData.BeforeKickoff, Ct);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        (await Store(other).IsProcessedAsync(Guid.Empty, Ct)).ShouldBeTrue();
    }

    private static IProcessedMessageStore Store(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IProcessedMessageStore>();
}
