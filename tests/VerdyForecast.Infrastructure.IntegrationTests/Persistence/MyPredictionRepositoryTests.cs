using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 自分の予想のリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか。複合型の列（予想スコア、％、写し）を同じ値で読み戻すこと、
/// 消した予想を返さないこと、同時の書き込みを rowversion で見つけて 409 にすること（脅威モデルの T11）。
/// </summary>
public class MyPredictionRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Saved_IsReadBackWithTheSameValues_WithAndWithoutPercentagesAndSnapshot()
    {
        var clock = new FakeTimeProvider(TestData.BeforeKickoff);
        var (withPercentages, verdy1) = await TestData.SaveScheduledMatchAsync(database);
        var (withoutPercentages, verdy2) = await TestData.SaveScheduledMatchAsync(database);
        var (notRevealed, verdy3) = await TestData.SaveScheduledMatchAsync(database);
        MyPrediction first, second, third;
        await using (var scope = database.CreateScope())
        {
            // 1つ目: ％を入れて、モデルの予想を見たあとに、％なしに変えた（写しには％がある）
            first = await CreateAsync(scope, withPercentages, verdy1, TeamOutcome.Win, 2, 1, Percentages(50, 30, 20), clock);
            clock.Advance(TimeSpan.FromMinutes(3).Add(TimeSpan.FromTicks(1)));
            first.RecordModelRevealed(clock);
            clock.Advance(TimeSpan.FromMinutes(5));
            first.Change(await MatchAsync(scope, withPercentages), TeamOutcome.Draw, Score(1, 1), null, clock).IsSuccess.ShouldBeTrue();

            // 2つ目: ％を入れずに、モデルの予想を見た（写しの％は null）
            second = await CreateAsync(scope, withoutPercentages, verdy2, TeamOutcome.Loss, 0, 2, null, clock);
            clock.Advance(TimeSpan.FromSeconds(1));
            second.RecordModelRevealed(clock);

            // 3つ目: まだ見ていない（写しなし）
            third = await CreateAsync(scope, notRevealed, verdy3, TeamOutcome.Win, 10, 0, Percentages(98, 1, 1), clock);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var predictions = Predictions(other);
        ShouldHaveSameValues((await predictions.FindByMatchAsync(withPercentages, Ct)).ShouldNotBeNull(), first);
        ShouldHaveSameValues((await predictions.FindByMatchAsync(withoutPercentages, Ct)).ShouldNotBeNull(), second);
        ShouldHaveSameValues((await predictions.FindByMatchAsync(notRevealed, Ct)).ShouldNotBeNull(), third);
    }

    [Fact]
    public async Task AddAsync_FindAndListReturnTheUnsavedPrediction()
    {
        var (matchId, verdy) = await TestData.SaveScheduledMatchAsync(database);
        await using var scope = database.CreateScope();

        var prediction = await CreateAsync(scope, matchId, verdy, TeamOutcome.Draw, 0, 0, null, new FakeTimeProvider(TestData.BeforeKickoff));

        (await Predictions(scope).FindByMatchAsync(matchId, Ct)).ShouldBeSameAs(prediction);
        (await Predictions(scope).ListByMatchesAsync([matchId], Ct)).ShouldHaveSingleItem().ShouldBeSameAs(prediction);
    }

    [Fact]
    public async Task ListByMatchesAsync_ReturnsSavedAndUnsavedPredictionsOfTheGivenMatchesOnly()
    {
        var clock = new FakeTimeProvider(TestData.BeforeKickoff);
        var (saved, verdy1) = await TestData.SaveScheduledMatchAsync(database);
        var (unsaved, verdy2) = await TestData.SaveScheduledMatchAsync(database);
        var (notAsked, verdy3) = await TestData.SaveScheduledMatchAsync(database);
        var (withoutPrediction, _) = await TestData.SaveScheduledMatchAsync(database);
        await using (var scope = database.CreateScope())
        {
            await CreateAsync(scope, saved, verdy1, TeamOutcome.Win, 1, 0, null, clock);
            await CreateAsync(scope, notAsked, verdy3, TeamOutcome.Win, 1, 0, null, clock);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var added = await CreateAsync(other, unsaved, verdy2, TeamOutcome.Loss, 1, 3, null, clock);

        // 指定しない試合の予想も、このスコープの変更の追跡に入れておく（追跡の中からも、指定の試合の分だけを返すこと）
        (await Predictions(other).FindByMatchAsync(notAsked, Ct)).ShouldNotBeNull();
        var listed = await Predictions(other).ListByMatchesAsync([saved, unsaved, withoutPrediction, saved], Ct);

        listed.Select(p => p.MatchId).ShouldBe([saved, unsaved], ignoreOrder: true);
        listed.ShouldContain(p => ReferenceEquals(p, added));
    }

    [Fact]
    public async Task ListByMatchesAsync_NoMatches_ReturnsEmpty()
    {
        await using var scope = database.CreateScope();

        (await Predictions(scope).ListByMatchesAsync([], Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Removed_IsNotReturnedBeforeSave_AndIsGoneAfterSave()
    {
        // EF Core は、消した（保存前の）予想を、変更の追跡の中からも DB の問い合わせの結果からも返すので、リポジトリで除く（フェイクと同じ約束）
        var (matchId, _) = await SavePredictionAsync();
        await using (var scope = database.CreateScope())
        {
            var predictions = Predictions(scope);
            var prediction = (await predictions.ListByMatchesAsync([matchId], Ct)).ShouldHaveSingleItem();

            await predictions.RemoveAsync(prediction, Ct);

            (await predictions.FindByMatchAsync(matchId, Ct)).ShouldBeNull();
            (await predictions.ListByMatchesAsync([matchId], Ct)).ShouldBeEmpty();
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        (await Predictions(other).FindByMatchAsync(matchId, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task RevealedAndSaved_DeleteFromAScopeThatReadEarlier_IsConflictAndKeepsThePrediction()
    {
        // 見る操作と消す操作が同時に来ても、見たあとの予想は消えない（脅威モデルの T11）。順番は「見て保存 → 先に読んでいた方が消して保存」
        // （逆の順では、rowversion がなくても0行の削除で失敗するので、確かめにならない）
        var clock = new FakeTimeProvider(TestData.BeforeKickoff.AddHours(1));
        var (matchId, _) = await SavePredictionAsync();
        await using var revealing = database.CreateScope();
        await using var deleting = database.CreateScope();
        var revealed = (await Predictions(revealing).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
        var toDelete = (await Predictions(deleting).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();

        revealed.RecordModelRevealed(clock);
        await UnitOfWork(revealing).SaveChangesAsync(Ct);

        // 消す側は、見る前の予想なので Domain の確かめを通る（DeleteMyPrediction と同じく、監査ログも一緒に足す）
        toDelete.CheckCanDelete(await MatchAsync(deleting, matchId), clock).IsSuccess.ShouldBeTrue();
        await Predictions(deleting).RemoveAsync(toDelete, Ct);
        await AuditLogPort(deleting).AddAsync(
            new AuditEntry(clock.GetUtcNow(), AuditTarget.MyPrediction, matchId, AuditAction.Deleted, [AuditItem.Choice, AuditItem.PredictedScore]),
            Ct);
        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(deleting).SaveChangesAsync(Ct));

        conflict.Error.ShouldBe(ApplicationErrors.ChangeConflict);
        conflict.SqlErrorNumber.ShouldBeNull();
        await using var other = database.CreateScope();
        var kept = (await Predictions(other).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
        kept.ModelRevealedAt.ShouldBe(revealed.ModelRevealedAt);
        kept.SnapshotAtModelReveal.ShouldNotBeNull().ShouldBe(revealed.SnapshotAtModelReveal);
        (await AuditActionsAsync(other, matchId)).ShouldNotContain(AuditAction.Deleted);
    }

    [Fact]
    public async Task ChangedAndSaved_ChangeFromAScopeThatReadEarlier_IsConflictAndKeepsTheFirstChange()
    {
        var clock = new FakeTimeProvider(TestData.BeforeKickoff.AddHours(1));
        var (matchId, _) = await SavePredictionAsync();
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        var inFirst = (await Predictions(first).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
        var inSecond = (await Predictions(second).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();

        inFirst.Change(await MatchAsync(first, matchId), TeamOutcome.Draw, Score(1, 1), null, clock).IsSuccess.ShouldBeTrue();
        await UnitOfWork(first).SaveChangesAsync(Ct);
        inSecond.Change(await MatchAsync(second, matchId), TeamOutcome.Loss, Score(0, 1), null, clock).IsSuccess.ShouldBeTrue();
        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(second).SaveChangesAsync(Ct));

        conflict.Error.ShouldBe(ApplicationErrors.ChangeConflict);
        await using var other = database.CreateScope();
        (await Predictions(other).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull().PredictedScore.ShouldBe(Score(1, 1));
    }

    [Fact]
    public async Task DeletedAndSaved_ChangeFromAScopeThatReadEarlier_IsConflict()
    {
        // 消した行がもうない更新（rowversion がなくても0行になる）も、同じ 409 にする
        var clock = new FakeTimeProvider(TestData.BeforeKickoff.AddHours(1));
        var (matchId, _) = await SavePredictionAsync();
        await using var deleting = database.CreateScope();
        await using var changing = database.CreateScope();
        var toDelete = (await Predictions(deleting).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
        var toChange = (await Predictions(changing).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();

        await Predictions(deleting).RemoveAsync(toDelete, Ct);
        await UnitOfWork(deleting).SaveChangesAsync(Ct);
        toChange.Change(await MatchAsync(changing, matchId), TeamOutcome.Draw, Score(2, 2), null, clock).IsSuccess.ShouldBeTrue();

        (await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(changing).SaveChangesAsync(Ct))).Error.ShouldBe(ApplicationErrors.ChangeConflict);
    }

    private static IMyPredictionRepository Predictions(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IMyPredictionRepository>();

    private static IAuditLog AuditLogPort(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IAuditLog>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private static TeamScore Score(int goalsFor, int goalsAgainst) => TeamScore.Create(goalsFor, goalsAgainst).Value;

    private static OutcomePercentages Percentages(int win, int draw, int loss) => OutcomePercentages.Create(win, draw, loss).Value;

    private static async Task<Match> MatchAsync(AsyncServiceScope scope, MatchId matchId) =>
        (await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(matchId, Ct)).ShouldNotBeNull();

    // 予想を作って、リポジトリに足す（保存はしない）
    private static async Task<MyPrediction> CreateAsync(
        AsyncServiceScope scope,
        MatchId matchId,
        TeamId verdy,
        TeamOutcome choice,
        int goalsFor,
        int goalsAgainst,
        OutcomePercentages? percentages,
        TimeProvider clock)
    {
        var prediction = MyPrediction.Create(await MatchAsync(scope, matchId), verdy, choice, Score(goalsFor, goalsAgainst), percentages, clock).Value;
        await Predictions(scope).AddAsync(prediction, Ct);
        return prediction;
    }

    // 新しい試合に、予想（勝ち 2-1、％なし）を入れて保存する
    private async Task<(MatchId MatchId, TeamId Verdy)> SavePredictionAsync()
    {
        var (matchId, verdy) = await TestData.SaveScheduledMatchAsync(database);
        await using var scope = database.CreateScope();
        await CreateAsync(scope, matchId, verdy, TeamOutcome.Win, 2, 1, null, new FakeTimeProvider(TestData.BeforeKickoff));
        await UnitOfWork(scope).SaveChangesAsync(Ct);
        return (matchId, verdy);
    }

    private static async Task<List<AuditAction>> AuditActionsAsync(AsyncServiceScope scope, MatchId matchId) =>
        await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().AuditLogs
            .Where(row => row.MatchId == matchId)
            .Select(row => row.Action)
            .ToListAsync(Ct);

    // 読み戻した予想が、保存した予想と同じ値か（写しは record なので、中の値で比べる）
    private static void ShouldHaveSameValues(MyPrediction actual, MyPrediction expected)
    {
        (actual.MatchId, actual.Choice, actual.PredictedScore, actual.Percentages, actual.EvaluationPercentages, actual.EvaluationSource)
            .ShouldBe((expected.MatchId, expected.Choice, expected.PredictedScore, expected.Percentages, expected.EvaluationPercentages, expected.EvaluationSource));
        (actual.EnteredAt, actual.UpdatedAt, actual.ModelRevealedAt).ShouldBe((expected.EnteredAt, expected.UpdatedAt, expected.ModelRevealedAt));
        actual.SnapshotAtModelReveal.ShouldBe(expected.SnapshotAtModelReveal);
        actual.ChangedAfterModelRevealed.ShouldBe(expected.ChangedAfterModelRevealed);
    }
}
