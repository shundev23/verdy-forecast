using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>マイグレーション。モデルを変えたのにマイグレーションを足し忘れると、ここで落ちる。</summary>
public class MigrationTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public void Model_HasNoChangesMissingFromMigrations()
    {
        // DB にはつながない（dotnet ef と同じ、設計時の作り方を使う）
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);

        db.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public async Task NewDatabase_HasEveryMigrationApplied()
    {
        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>();

        (await db.Database.GetAppliedMigrationsAsync(TestContext.Current.CancellationToken)).ShouldBe(db.Database.GetMigrations());
    }
}
