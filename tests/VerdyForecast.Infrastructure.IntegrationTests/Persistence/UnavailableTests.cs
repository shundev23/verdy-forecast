using System.Net;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// DB が使えないときに、PersistenceUnavailableException（503）にすること（作業指示書の「4-1b の方針で決めたこと」）。
/// 実行戦略は、小さな設定（やり直し1回、待ち0）で直接使う。やり直しを使い切ったときは、TimeoutException を投げる操作で確かめる。
/// 保存の途中の失敗は、本物の SqlException を手で包んだ DbUpdateException を渡して確かめる（使い切った形は、手で作った
/// RetryLimitExceededException でさらに包む）。EF Core が保存の失敗を包むことは、このテストでは確かめていない。本番の設定（8回、30秒）で
/// やり直しを使い切らせるテストは作らない（1回で約2分待つため。testing.md）。DI の設定が本番のままであることは、DependencyInjectionTests で
/// 確かめる。重大度の境目（19と20）は、本番の DI の問い合わせで確かめる。
/// DB につながらないときと応答しないときは、本番の DI のまま、問い合わせ、保存、取得を試した記録の保存を通して確かめる。
/// </summary>
public class UnavailableTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TransientFailureUntilRetriesRunOut_IsUnavailable()
    {
        await using var scope = database.CreateScope();
        var strategy = SmallStrategy(scope);
        var attempts = 0;

        var exception = await Should.ThrowAsync<PersistenceUnavailableException>(() =>
            strategy.ExecuteAsync<int, int>(0, (_, _, _) => { attempts++; throw new TimeoutException(); }, null, Ct));

        attempts.ShouldBe(2);
        (exception.Error, exception.SqlErrorNumber).ShouldBe((ApplicationErrors.DatabaseUnavailable, null as int?));
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public async Task TransientFailureUntilRetriesRunOut_IsUnavailable_WhenRunSynchronously()
    {
        await using var scope = database.CreateScope();
        var strategy = SmallStrategy(scope);
        var attempts = 0;

        Should.Throw<PersistenceUnavailableException>(() => strategy.Execute<int, int>(0, (_, _) => { attempts++; throw new TimeoutException(); }, null));

        attempts.ShouldBe(2);
    }

    [Fact]
    public async Task TransientFailureThenSuccess_ReturnsTheResult()
    {
        await using var scope = database.CreateScope();
        var strategy = SmallStrategy(scope);
        var attempts = 0;

        var result = await strategy.ExecuteAsync<int, int>(
            0,
            (_, _, _) => ++attempts == 1 ? throw new TimeoutException() : Task.FromResult(42),
            null,
            Ct);

        (result, attempts).ShouldBe((42, 2));
    }

    [Fact]
    public async Task RetriesRunOutOnASave_HasTheNumberOfTheInnerSqlException()
    {
        // やり直しを使い切った保存の失敗は、RetryLimitExceededException、DbUpdateException、SqlException の順に包まれる。番号は内側から取る
        var sqlError = await RawSql.RaisedErrorAsync(database, 16);
        await using var scope = database.CreateScope();
        var strategy = SmallStrategy(scope);

        var exception = await Should.ThrowAsync<PersistenceUnavailableException>(() => strategy.ExecuteAsync<int, int>(
            0, (_, _, _) => throw new RetryLimitExceededException("やり直しを使い切った", new DbUpdateException("保存の失敗", sqlError)), null, Ct));

        exception.SqlErrorNumber.ShouldBe(RawSql.RaisedError);
    }

    public static TheoryData<string> NotTransientFailures =>
        ["invalid", "update", "updateWithSqlError", "updateWithTimeout", "canceled", "canceledSqlCommand"];

    [Theory]
    [MemberData(nameof(NotTransientFailures))]
    public async Task NotTransientFailure_IsThrownAsItIsWithoutRetry(string kind)
    {
        // プログラムの誤り、保存の失敗、取り消しは、503 にしない。保存の失敗のうち、重大度20未満の SqlException（一意の違反などは、
        // EfUnitOfWork が 409 か 500 にする）と、コマンドの待ち時間切れ（ロックの待ちでも起き、DB が使えないとは限らない）は、500 のまま。
        // 取り消しは、OperationCanceledException と、SqlClient が問い合わせを取り消したときの SqlException（包まれていない）の両方で確かめる
        Exception failure = kind switch
        {
            "invalid" => new InvalidOperationException("誤り"),
            "update" => new DbUpdateException("保存の失敗", new InvalidOperationException("内側")),
            "updateWithSqlError" => new DbUpdateException("保存の失敗", await RawSql.RaisedErrorAsync(database, 19)),
            "updateWithTimeout" => new DbUpdateException("保存の失敗", await RawSql.TimedOutAsync(database)),
            "canceledSqlCommand" => await RawSql.CanceledAsync(database),
            _ => new OperationCanceledException(),
        };
        await using var scope = database.CreateScope();
        var strategy = SmallStrategy(scope);
        var attempts = 0;

        var thrown = await Record.ExceptionAsync(() =>
            strategy.ExecuteAsync<int, int>(0, (_, _, _) => { attempts++; throw failure; }, null, Ct));

        thrown.ShouldBeSameAs(failure);
        attempts.ShouldBe(1);
    }

    [Fact]
    public async Task SaveFailureWrappingSeverity20_IsUnavailable()
    {
        // 保存のバッチの途中の失敗は、EF Core が DbUpdateException で包む。内側が重大度20以上（保存中のセッションの KILL など）なら 503
        var fatal = await RawSql.RaisedErrorAsync(database, 20);
        await using var scope = database.CreateScope();
        var strategy = SmallStrategy(scope);
        var attempts = 0;

        var exception = await Should.ThrowAsync<PersistenceUnavailableException>(() =>
            strategy.ExecuteAsync<int, int>(0, (_, _, _) => { attempts++; throw new DbUpdateException("保存の失敗", fatal); }, null, Ct));

        (exception.SqlErrorNumber, attempts).ShouldBe((RawSql.RaisedError, 1));
    }

    [Fact]
    public async Task QueryErrorBelowSeverity20_IsThrownAsItIs()
    {
        // 重大度20未満の SqlException（文の誤り、マイグレーションの当て忘れなど）は、503 にしない（500 のまま）。境目のすぐ下の19で確かめる
        var error = await Should.ThrowAsync<SqlException>(() => QueryRaisingErrorAsync(19));

        (error.Number, error.Class).ShouldBe((RawSql.RaisedError, (byte)19));
    }

    [Fact]
    public async Task QueryErrorOfSeverity20_IsUnavailable()
    {
        // 重大度20以上では、サーバーが接続を切る（接続が使えなくなった）ので、503
        var exception = await Should.ThrowAsync<PersistenceUnavailableException>(() => QueryRaisingErrorAsync(20));

        exception.SqlErrorNumber.ShouldBe(RawSql.RaisedError);
    }

    [Fact]
    public async Task ClosedPort_QueryAndSaves_AreUnavailable()
    {
        // つながらない DB（閉じたポート）。接続の失敗（重大度20。番号は OS で違う）は、EF Core が一時的なエラーとみなさず、やり直さないので、
        // 待ちは接続の待ち時間だけ
        var exceptions = await QueryAndSavesAsync("tcp:127.0.0.1,1");

        exceptions.ShouldAllBe(exception => exception.SqlErrorNumber != null);
    }

    [Fact]
    public async Task UnresponsiveServer_QueryAndSaves_AreUnavailable()
    {
        // TCP の接続は受けるのに応答しない DB（一時停止したコンテナなど）。ログインの前の待ち時間切れ（-2）も、EF Core はやり直さない
        using var listener = new TcpListener(IPAddress.Loopback, 0);

        // 接続は OS が受ける。受け取らず、何も返さない
        listener.Start();
        var exceptions = await QueryAndSavesAsync($"tcp:127.0.0.1,{((IPEndPoint)listener.LocalEndpoint).Port}");

        exceptions.ShouldAllBe(exception => exception.SqlErrorNumber == RawSql.TimeoutExpired);
    }

    // 本番の DI の DbContext の問い合わせ（実行戦略を通る）で、決まった重大度のエラーを起こす
    private async Task QueryRaisingErrorAsync(int severity)
    {
        await using var scope = database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>();

        await db.Database.SqlQueryRaw<int>("RAISERROR(N'テストのエラー', {0}, 1) WITH LOG; SELECT 1 AS [Value]", severity).ToListAsync(Ct);
    }

    // 使えない DB に、本番の DI のまま、問い合わせ、保存、取得を試した記録の保存をして、3つとも 503 の例外になることを確かめる
    private static async Task<PersistenceUnavailableException[]> QueryAndSavesAsync(string dataSource)
    {
        var connectionString = new SqlConnectionStringBuilder
        {
            DataSource = dataSource,
            InitialCatalog = "unavailable",
            UserID = "verdy_test",
            Password = Guid.NewGuid().ToString("N"),
            ConnectTimeout = 2,
            Pooling = false,
            Encrypt = SqlConnectionEncryptOption.Optional,
        }.ConnectionString;
        await using var services = new ServiceCollection().AddVerdyForecastSql(connectionString).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();

        // 問い合わせ（スコープの DbContext）
        var query = await Should.ThrowAsync<PersistenceUnavailableException>(() => scope.ServiceProvider.GetRequiredService<ITeamRepository>().ListAsync(Ct));

        // 保存（スコープの DbContext。HiLo の採番がない監査ログで確かめる）
        await scope.ServiceProvider.GetRequiredService<IAuditLog>()
            .AddAsync(new AuditEntry(TestData.BeforeKickoff, AuditTarget.MyPrediction, new MatchId(1), AuditAction.Created, [AuditItem.Choice]), Ct);
        var save = await Should.ThrowAsync<PersistenceUnavailableException>(() => scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        // 取得を試した記録（工場で作る DbContext）
        var fetchLog = await Should.ThrowAsync<PersistenceUnavailableException>(() =>
            scope.ServiceProvider.GetRequiredService<IFetchLog>().RecordAsync(new FetchAttempt(TestData.NewSource(), TestData.BeforeKickoff, null), Ct));

        return [query, save, fetchLog];
    }

    // 本番と同じクラスを、やり直し1回、待ち0で作る
    private static VerdyForecastExecutionStrategy SmallStrategy(AsyncServiceScope scope) =>
        new(scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().GetService<ExecutionStrategyDependencies>(), 1, TimeSpan.Zero);
}
