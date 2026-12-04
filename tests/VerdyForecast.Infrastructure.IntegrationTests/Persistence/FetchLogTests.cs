using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>取得を試した記録（FetchLogs）。ユースケースの保存とは別に、すぐに保存される（作業指示書 3-2c、3-2c-2、3-2d）。</summary>
public class FetchLogTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static readonly DateTimeOffset _attemptedAt = new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero).AddTicks(7654321);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RecordAsync_IsSavedImmediatelyWithoutUnitOfWork()
    {
        var source = TestData.NewSource();
        await RecordAsync(new FetchAttempt(source, _attemptedAt, ErrorCode: null));

        // 100ns の細かさで、そのまま戻る（秒で切ると、同じ回の取得がメッセージの日時より前になるため）
        (await LastAttemptAsync(source)).ShouldBe(new FetchAttempt(source, _attemptedAt, null));
    }

    [Fact]
    public async Task RecordAsync_DoesNotSavePendingRepositoryChanges()
    {
        // 取り込みの途中で記録しても、リポジトリの保存待ちの変更は一緒に保存されない（取り込みが失敗したら、変更は残らない）
        var source = TestData.NewSource();
        var teamId = new ExternalId(source, "team-1");
        await using (var scope = database.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(Team.Create(TestData.NameOf("チーム1")), teamId, Ct);
            await scope.ServiceProvider.GetRequiredService<IFetchLog>().RecordAsync(new FetchAttempt(source, _attemptedAt, null), Ct);
        }

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<ITeamRepository>().FindByExternalIdAsync(teamId, Ct)).ShouldBeNull();
        (await LastAttemptAsync(source)).ShouldNotBeNull();
    }

    [Fact]
    public async Task FindLastAttemptAsync_ChoosesByAttemptedAtNotByInsertionOrder()
    {
        var source = TestData.NewSource();
        await RecordAsync(new FetchAttempt(source, _attemptedAt, "source.unavailable"));
        await RecordAsync(new FetchAttempt(source, _attemptedAt.AddTicks(-1), null));

        (await LastAttemptAsync(source)).ShouldBe(new FetchAttempt(source, _attemptedAt, "source.unavailable"));
    }

    [Fact]
    public async Task FindLastAttemptAsync_SameAttemptedAt_ReturnsTheOneAddedLater()
    {
        var source = TestData.NewSource();
        await RecordAsync(new FetchAttempt(source, _attemptedAt, null));
        await RecordAsync(new FetchAttempt(source, _attemptedAt, "source.quotaExceeded"));

        (await LastAttemptAsync(source)).ShouldBe(new FetchAttempt(source, _attemptedAt, "source.quotaExceeded"));
    }

    [Fact]
    public async Task FindLastSuccessAsync_SkipsLaterFailuresAndOtherSources()
    {
        var source = TestData.NewSource();
        var otherSource = TestData.NewSource();
        await RecordAsync(new FetchAttempt(source, _attemptedAt.AddHours(-2), null));
        await RecordAsync(new FetchAttempt(source, _attemptedAt, "source.unavailable"));
        await RecordAsync(new FetchAttempt(otherSource, _attemptedAt.AddHours(-1), null));

        await using var scope = database.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<IFetchLogReader>();
        (await reader.FindLastSuccessAsync(source, Ct)).ShouldBe(new FetchAttempt(source, _attemptedAt.AddHours(-2), null));
    }

    [Fact]
    public async Task FindLast_NoRecords_ReturnsNull()
    {
        await using var scope = database.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<IFetchLogReader>();

        (await reader.FindLastAttemptAsync(TestData.NewSource(), Ct)).ShouldBeNull();
        (await reader.FindLastSuccessAsync(TestData.NewSource(), Ct)).ShouldBeNull();
    }

    private async Task RecordAsync(FetchAttempt attempt)
    {
        await using var scope = database.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IFetchLog>().RecordAsync(attempt, Ct);
    }

    private async Task<FetchAttempt?> LastAttemptAsync(string source)
    {
        await using var scope = database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IFetchLogReader>().FindLastAttemptAsync(source, Ct);
    }
}
