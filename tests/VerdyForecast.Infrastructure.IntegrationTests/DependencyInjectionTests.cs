using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests;

/// <summary>DI の登録（AddVerdyForecastSql）。結合テストは、どれもこの登録からポートを取り出して使う。</summary>
public class DependencyInjectionTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task FetchLogPorts_AreTheSameInstanceInAScope()
    {
        // 記録を足すポートと読むだけのポートは、同じクラスの同じインスタンス（作業指示書 3-2d の 4-1 への申し送り）
        await using var scope = database.CreateScope();

        scope.ServiceProvider.GetRequiredService<IFetchLogReader>().ShouldBeSameAs(scope.ServiceProvider.GetRequiredService<IFetchLog>());
    }

    [Fact]
    public async Task DbContext_IsOnePerScope()
    {
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();

        first.ServiceProvider.GetRequiredService<VerdyForecastDbContext>()
            .ShouldBeSameAs(first.ServiceProvider.GetRequiredService<VerdyForecastDbContext>());
        first.ServiceProvider.GetRequiredService<VerdyForecastDbContext>()
            .ShouldNotBeSameAs(second.ServiceProvider.GetRequiredService<VerdyForecastDbContext>());
    }

    [Fact]
    public async Task ScopedAndFactoryContexts_RetryTransientFailuresEightTimesUpToThirtySeconds()
    {
        // 無料枠の DB は15分使わないと止まり、再開の最初の接続がエラー 40613 になる。再開の1分ほどを待てるように、
        // 8回、待ちの上限30秒でやり直す（待ちの合計で約2分。作業指示書の「4-1 の方針で決めたこと」）
        await using var scope = database.CreateScope();
        await using var fromFactory = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<VerdyForecastDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);
        var scoped = scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>();

        foreach (var db in new[] { scoped, fromFactory })
        {
            var strategy = db.Database.CreateExecutionStrategy().ShouldBeAssignableTo<ExecutionStrategy>();
            strategy.RetriesOnFailure.ShouldBeTrue();
            (strategy.MaxRetryCount, strategy.MaxRetryDelay).ShouldBe((8, TimeSpan.FromSeconds(30)));
        }
    }
}
