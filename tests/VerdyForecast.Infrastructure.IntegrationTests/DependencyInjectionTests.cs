using Azure.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;
using VerdyForecast.Infrastructure.Storage;

namespace VerdyForecast.Infrastructure.IntegrationTests;

/// <summary>DI の登録（AddVerdyForecastSql、AddVerdyForecastBlobStorage）。結合テストは、どれもこの登録からポートを取り出して使う。</summary>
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

        // 実行戦略は、DB が使えないときに 503 の例外にするクラス（作業指示書の「4-1b の方針で決めたこと」。変換は UnavailableTests）
        foreach (var db in new[] { scoped, fromFactory })
        {
            var strategy = db.Database.CreateExecutionStrategy().ShouldBeOfType<VerdyForecastExecutionStrategy>();
            strategy.RetriesOnFailure.ShouldBeTrue();
            (strategy.MaxRetryCount, strategy.MaxRetryDelay).ShouldBe((8, TimeSpan.FromSeconds(30)));
        }
    }

    [Fact]
    public async Task Ports_AreRegisteredPerScope()
    {
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();

        foreach (var port in new[]
        {
            typeof(IPlayerRepository), typeof(ITagRepository), typeof(IMyPredictionRepository), typeof(IMatchReviewRepository), typeof(IAuditLog),
            typeof(IModelVersionRepository), typeof(IForecastRepository), typeof(ITeamRatingRepository), typeof(IEvaluationRepository),
            typeof(IProcessedMessageStore), typeof(IRawDataStore), typeof(ISnapshotStore),
        })
        {
            first.ServiceProvider.GetRequiredService(port).ShouldBeSameAs(first.ServiceProvider.GetRequiredService(port));
            first.ServiceProvider.GetRequiredService(port).ShouldNotBeSameAs(second.ServiceProvider.GetRequiredService(port));
        }
    }

    [Fact]
    public void AddVerdyForecastBlobStorage_WithACredential_ResolvesTheBlobStores()
    {
        // 本番のつなぎ方（マネージド ID の資格情報）。登録だけでは、Blob にも DB にもつながない
        using var provider = new ServiceCollection()
            .AddVerdyForecastSql("Server=127.0.0.1,1;Database=unused")
            .AddVerdyForecastBlobStorage(new Uri("https://example.blob.core.windows.net/"), new UnusedCredential())
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IRawDataStore>().ShouldBeOfType<BlobRawDataStore>();
        scope.ServiceProvider.GetRequiredService<ISnapshotStore>().ShouldBeOfType<BlobSnapshotStore>();
    }

    [Fact]
    public void AddVerdyForecastBlobStorage_HttpEndpoint_Throws() =>
        Should.Throw<ArgumentException>(() => new ServiceCollection()
                .AddVerdyForecastBlobStorage(new Uri("http://127.0.0.1:10000/devstoreaccount1"), new UnusedCredential()))
            .ParamName.ShouldBe("blobServiceUri");

    [Fact]
    public void AddVerdyForecastBlobStorage_NullArguments_Throw()
    {
        var services = new ServiceCollection();
        var uri = new Uri("https://example.blob.core.windows.net/");

        Should.Throw<ArgumentNullException>(() => services.AddVerdyForecastBlobStorage(null!, new UnusedCredential())).ParamName.ShouldBe("blobServiceUri");
        Should.Throw<ArgumentNullException>(() => services.AddVerdyForecastBlobStorage(uri, null!)).ParamName.ShouldBe("credential");
        Should.Throw<ArgumentNullException>(() => ((IServiceCollection)null!).AddVerdyForecastBlobStorage(uri, new UnusedCredential()))
            .ParamName.ShouldBe("services");
    }

    // 呼ばれない資格情報（登録の確かめだけで、トークンは取らない）
    private sealed class UnusedCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("登録の確かめでは、トークンを取らない。");

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("登録の確かめでは、トークンを取らない。");
    }
}
