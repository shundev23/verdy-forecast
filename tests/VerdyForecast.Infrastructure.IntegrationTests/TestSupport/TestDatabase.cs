using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Domain.Players;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>
/// テストクラスごとの DB。毎回新しい名前で作り、マイグレーションを当てる（同じ名前の DB を作り直すと、HiLo で取った番号と重なるため）。
/// ポートは、本番と同じ DI の登録（AddVerdyForecastSql と AddVerdyForecastBlobStorage。Blob は Azurite）から取り出す。同じクラスのテストは同じ DB を使うので、
/// テストごとに別の取得元の名前を使い、ID の値そのものや全件の数を期待値にしない（testing.md）。
/// </summary>
public sealed class TestDatabase(SqlServerContainer server, AzuriteStorage storage) : IAsyncLifetime
{
    private ServiceProvider? _services;
    private int _lastShirtNumber;

    public string ConnectionString { get; } = server.ConnectionStringFor("verdy_test_" + Guid.NewGuid().ToString("N"));

    public IServiceProvider Services => _services ?? throw new InvalidOperationException("DB の準備の前です。");

    public async ValueTask InitializeAsync()
    {
        // スコープの誤り（スコープのものをルートから取るなど）も見つけられるように、確かめつきで組み立てる
        _services = new ServiceCollection()
            .AddVerdyForecastSql(ConnectionString)
            .AddVerdyForecastBlobStorage(storage.Client)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().Database.MigrateAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }
    }

    /// <summary>1つのユースケースの実行に当たる DI のスコープ（DbContext は、スコープごとに1つ）。</summary>
    public AsyncServiceScope CreateScope() => Services.CreateAsyncScope();

    /// <summary>
    /// この DB（テストクラス）の中で重ならない背番号（在籍中の選手の背番号には一意の索引があるので、在籍中の選手を足すテストは、ここで取った番号を使う）。
    /// 1クラスで99を超えると例外になる。
    /// </summary>
    public ShirtNumber NextShirtNumber() => ShirtNumber.Create(Interlocked.Increment(ref _lastShirtNumber)).Value;
}
