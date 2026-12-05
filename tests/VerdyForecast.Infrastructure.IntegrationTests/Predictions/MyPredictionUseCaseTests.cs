using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Predictions;

/// <summary>
/// 自分の予想のユースケース（SaveMyPrediction、DeleteMyPrediction）を、本物の DB で動かす。1回の実行を1つのスコープで動かし（本番の入口と同じ）、
/// 予想と監査ログが一緒に保存されること、同じ内容なら何も保存しないことを、別のスコープで読み戻して確かめる。
/// </summary>
public class MyPredictionUseCaseTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateChangeAndDelete_AreSavedWithAuditLogs()
    {
        var source = TestData.NewSource();
        var verdyExternalId = new ExternalId(source, "verdy");
        var verdy = await TestData.SaveTeamAsync(database, "ヴェルディ", verdyExternalId);
        var opponent = await TestData.SaveTeamAsync(database, "相手", new ExternalId(source, "opponent"));
        var matchId = await SaveMatchAsync(TestData.ScheduledMatch(verdy, opponent), new ExternalId(source, "match"));
        var settings = new VerdyTeamSettings(verdyExternalId);
        var clock = new FakeTimeProvider(TestData.BeforeKickoff);
        var created = new SaveMyPredictionCommand(matchId, TeamOutcome.Win, 2, 1, 50, 30, 20);

        // 入れる。同じ内容をもう一度送ると、何もしない（監査ログも増えない）
        (await SaveAsync(created, settings, clock)).Value.ShouldBe(SaveKind.Created);
        var createdAt = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromMinutes(10));
        (await SaveAsync(created, settings, clock)).Value.ShouldBe(SaveKind.Unchanged);

        // 変える（％を外す）
        clock.Advance(TimeSpan.FromMinutes(10));
        (await SaveAsync(new SaveMyPredictionCommand(matchId, TeamOutcome.Draw, 1, 1, null, null, null), settings, clock)).Value.ShouldBe(SaveKind.Changed);
        var changedAt = clock.GetUtcNow();
        await using (var scope = database.CreateScope())
        {
            var saved = (await scope.ServiceProvider.GetRequiredService<IMyPredictionRepository>().FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
            (saved.Choice, saved.PredictedScore, saved.Percentages, saved.EvaluationSource).ShouldBe(
                (TeamOutcome.Draw, TeamScore.Create(1, 1).Value, null, EvaluationPercentagesSource.ConvertedByRuleV1));
            (saved.EnteredAt, saved.UpdatedAt).ShouldBe((createdAt, changedAt));
        }

        // 消す
        clock.Advance(TimeSpan.FromMinutes(10));
        (await DeleteAsync(matchId, clock)).IsSuccess.ShouldBeTrue();
        var deletedAt = clock.GetUtcNow();

        await using var reading = database.CreateScope();
        (await reading.ServiceProvider.GetRequiredService<IMyPredictionRepository>().FindByMatchAsync(matchId, Ct)).ShouldBeNull();
        var audit = await AuditRowsAsync(reading, matchId);
        audit.Select(row => (row.OccurredAt, row.Target, row.Action)).ShouldBe(
        [
            (createdAt, AuditTarget.MyPrediction, AuditAction.Created),
            (changedAt, AuditTarget.MyPrediction, AuditAction.Changed),
            (deletedAt, AuditTarget.MyPrediction, AuditAction.Deleted),
        ]);
        audit[0].Items.ShouldBe([AuditItem.Choice, AuditItem.PredictedScore, AuditItem.Percentages], ignoreOrder: true);
        audit[1].Items.ShouldBe([AuditItem.Choice, AuditItem.PredictedScore, AuditItem.Percentages], ignoreOrder: true);
        audit[2].Items.ShouldBe([AuditItem.Choice, AuditItem.PredictedScore], ignoreOrder: true);
    }

    private async Task<MatchId> SaveMatchAsync(Match match, ExternalId externalId)
    {
        await using var scope = database.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMatchRepository>().AddAsync(match, externalId, Ct);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return match.Id;
    }

    // 1回の実行を、1つのスコープで動かす
    private async Task<Result<SaveKind>> SaveAsync(SaveMyPredictionCommand command, VerdyTeamSettings settings, TimeProvider clock)
    {
        await using var scope = database.CreateScope();
        var services = scope.ServiceProvider;
        var useCase = new SaveMyPrediction(
            services.GetRequiredService<IMatchRepository>(),
            services.GetRequiredService<ITeamRepository>(),
            services.GetRequiredService<IMyPredictionRepository>(),
            services.GetRequiredService<IAuditLog>(),
            services.GetRequiredService<IUnitOfWork>(),
            settings,
            clock);
        return await useCase.ExecuteAsync(command, Ct);
    }

    private async Task<Result> DeleteAsync(MatchId matchId, TimeProvider clock)
    {
        await using var scope = database.CreateScope();
        var services = scope.ServiceProvider;
        var useCase = new DeleteMyPrediction(
            services.GetRequiredService<IMatchRepository>(),
            services.GetRequiredService<IMyPredictionRepository>(),
            services.GetRequiredService<IAuditLog>(),
            services.GetRequiredService<IUnitOfWork>(),
            clock);
        return await useCase.ExecuteAsync(matchId, Ct);
    }

    private static async Task<List<SavedAuditRow>> AuditRowsAsync(AsyncServiceScope scope, MatchId matchId) =>
        await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().AuditLogs
            .AsNoTracking()
            .Where(row => row.MatchId == matchId)
            .OrderBy(row => row.OccurredAt)
            .Select(row => new SavedAuditRow(row.OccurredAt, row.Target, row.Action, row.Items.Select(item => item.Item).ToList()))
            .ToListAsync(Ct);

    private sealed record SavedAuditRow(DateTimeOffset OccurredAt, AuditTarget Target, AuditAction Action, List<AuditItem> Items);
}
