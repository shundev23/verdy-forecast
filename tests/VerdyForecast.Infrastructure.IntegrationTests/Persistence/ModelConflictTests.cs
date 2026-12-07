using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 処理済みのメッセージと、計算し直す記録（レーティング、答え合わせ）の同時の保存（作業指示書の「4-1c で決めたこと」の④）。
/// 同じメッセージの2回の処理は、処理済みの記録の主キーが最初にぶつかれば、あとの保存を 409 にする（キューから届き直したときに処理済みになる。
/// 答え合わせの新しい行が先にぶつかると 500 のまま。PostMatch の DuplicateRatingsRecalculatedTests）。
/// 計算し直す処理は同時に動かさない決まりなので、記録の主キーの違反は 500 のまま（決まりが崩れたしるしとして、例外のアラートで気づく）。
/// 同時に動いたときの、同じ行の別の列の変更が混ざることは、受け入れた限界として、ここで形を固定する。
/// </summary>
public class ModelConflictTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SameMessageMarkedFromTwoScopes_SecondSaveIsChangeConflict()
    {
        var messageId = Guid.NewGuid();
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await Store(first).MarkProcessedAsync(messageId, TestData.BeforeKickoff, Ct);
        await Store(second).MarkProcessedAsync(messageId, TestData.BeforeKickoff.AddSeconds(1), Ct);

        await UnitOfWork(first).SaveChangesAsync(Ct);
        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(second).SaveChangesAsync(Ct));

        (conflict.Error, conflict.SqlErrorNumber).ShouldBe((ApplicationErrors.ChangeConflict, (int?)RawSql.DuplicateKeyInUniqueConstraint));
        conflict.InnerException.ShouldBeNull();
        (await RawSql.ScalarAsync(database, "SELECT ProcessedAt FROM ProcessedMessages WHERE MessageId = @id", new SqlParameter("@id", messageId)))
            .ShouldBe(TestData.BeforeKickoff);
    }

    [Fact]
    public async Task TeamRatingsOfTheSameMatchAddedFromTwoScopes_SecondSaveStaysDbUpdateException()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await TeamRatings(first).ReplaceAllAsync(version, [Change(matches[0], home, away, 1510, 1490)], Ct);
        await TeamRatings(second).ReplaceAllAsync(version, [Change(matches[0], home, away, 1520, 1480)], Ct);

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldStayDuplicateKeyAsync(second);
    }

    [Fact]
    public async Task EvaluationsOfTheSameMatchAddedFromTwoScopes_SecondSaveStaysDbUpdateException()
    {
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await Evaluations(first).ReplaceForMatchAsync(matches[0], [Baseline(matches[0], 0.25)], Ct);
        await Evaluations(second).ReplaceForMatchAsync(matches[0], [Baseline(matches[0], 0.5)], Ct);

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldStayDuplicateKeyAsync(second);
    }

    [Fact]
    public async Task TeamRatingChangedInDifferentColumnsFromTwoScopes_BothChangesRemain()
    {
        // ④で受け入れた限界: どちらも相手の保存の前に読むと、変わった列だけの UPDATE が、同じ行に混ざる（計算し直す処理は同時に動かさない）
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var stored = Change(matches[0], home, away, 1510, 1490);
        await using (var scope = database.CreateScope())
        {
            await TeamRatings(scope).ReplaceAllAsync(version, [stored], Ct);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await TeamRatings(first).ListAsync(version, Ct)).Count.ShouldBe(1);
        (await TeamRatings(second).ListAsync(version, Ct)).Count.ShouldBe(1);
        await TeamRatings(first).ReplaceAllAsync(version, [stored with { Home = stored.Home with { After = 1515 } }], Ct);
        await TeamRatings(second).ReplaceAllAsync(version, [stored with { Away = stored.Away with { After = 1485 } }], Ct);

        await UnitOfWork(first).SaveChangesAsync(Ct);
        await UnitOfWork(second).SaveChangesAsync(Ct);

        await using var other = database.CreateScope();
        (await TeamRatings(other).ListAsync(version, Ct)).ShouldMatch(
            [stored with { Home = stored.Home with { After = 1515 }, Away = stored.Away with { After = 1485 } }]);
    }

    [Fact]
    public async Task TeamRatingRemovedByOneScopeAndChangedByAnother_SecondSaveIsChangeConflict()
    {
        // 片方が消した行をもう片方が変えると、0行の UPDATE（DbUpdateConcurrencyException）で 409 になる（表を問わない。EfUnitOfWork）
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var stored = Change(matches[0], home, away, 1510, 1490);
        await using (var scope = database.CreateScope())
        {
            await TeamRatings(scope).ReplaceAllAsync(version, [stored], Ct);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await TeamRatings(first).ReplaceAllAsync(version, [], Ct);
        await TeamRatings(second).ReplaceAllAsync(version, [stored with { Home = stored.Home with { After = 1515 } }], Ct);

        await UnitOfWork(first).SaveChangesAsync(Ct);
        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(second).SaveChangesAsync(Ct));

        (conflict.Error, conflict.SqlErrorNumber).ShouldBe((ApplicationErrors.ChangeConflict, (int?)null));
        await using var other = database.CreateScope();
        (await TeamRatings(other).ListAsync(version, Ct)).ShouldBeEmpty();
    }

    private static IProcessedMessageStore Store(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IProcessedMessageStore>();

    private static ITeamRatingRepository TeamRatings(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ITeamRatingRepository>();

    private static IEvaluationRepository Evaluations(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IEvaluationRepository>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private static RatingChange Change(MatchId matchId, TeamId home, TeamId away, double homeAfter, double awayAfter) =>
        new(matchId, KickoffTime.From(TestData.Kickoff), new TeamRatingChange(home, 1500, homeAfter), new TeamRatingChange(away, 1500, awayAfter));

    private static MatchEvaluation Baseline(MatchId matchId, double rps) =>
        new(matchId, EvaluationSubject.UniformBaseline, new PredictionEvaluation(new ForecastScores(rps, rps, rps, Hit: false), Score: null), Forecast: null);

    // 主キーの違反（2627）が、409 にならずに DbUpdateException のまま出る
    private static async Task ShouldStayDuplicateKeyAsync(AsyncServiceScope scope)
    {
        var exception = await Should.ThrowAsync<DbUpdateException>(() => UnitOfWork(scope).SaveChangesAsync(Ct));

        exception.ShouldNotBeOfType<DbUpdateConcurrencyException>();
        exception.InnerException.ShouldBeOfType<SqlException>().Number.ShouldBe(RawSql.DuplicateKeyInUniqueConstraint);
    }
}
