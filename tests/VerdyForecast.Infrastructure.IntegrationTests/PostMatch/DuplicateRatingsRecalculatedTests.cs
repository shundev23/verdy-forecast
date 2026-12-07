using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.PostMatch;
using VerdyForecast.Domain.Common;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.PostMatch;

/// <summary>
/// 同じ RatingsRecalculated のメッセージを、2つの処理が同時に処理したとき（作業指示書の「4-1c で決めたこと」の④）。どちらも同じ答え合わせの行を
/// 足すので、あとの保存は、処理済みの記録より先に答え合わせの結果の主キーでぶつかり、409 にならずに DbUpdateException（500）のまま出る
/// （EF Core は、つながりのない表の文を表の名前の順に送り、EfUnitOfWork は最初のエラーだけを見るため）。409 になるとき（DuplicateMessageTests）と
/// 同じく、届き直したメッセージは処理済みとして扱われる。あとの処理の書き込みは、どの行も先の処理の行とぶつかるので、巻き戻ったかは
/// このテストでは見えない（巻き戻りは、DuplicateMessageTests の予想の行で確かめる）。
/// これらのユースケースは、DB のすべての試合とバージョンを読むので、このクラスはこのテストだけにする。
/// </summary>
public class DuplicateRatingsRecalculatedTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SameRatingsRecalculatedProcessedTwiceAtOnce_LaterSaveFailsOnTheEvaluationsKeyAndWritesNothing()
    {
        var data = await ModelData.SaveTwoSeasonsAsync(database);
        var clock = new FakeTimeProvider(TestData.BeforeKickoff);
        var message = new MatchEventMessage(Guid.NewGuid(), MatchEventType.RatingsRecalculated, data.Finished[1], TestData.BeforeKickoff.AddHours(-1));

        // あとの処理の保存の直前に、先の処理を最後まで動かす（どちらも、相手の保存の前に「処理済みでない」と見て、答え合わせの行を足す）
        await using var earlier = database.CreateScope();
        await using var later = database.CreateScope();
        var earlierUseCases = new ModelUseCases(earlier, data.Settings, clock);
        var laterUseCases = new ModelUseCases(later, data.Settings, clock);
        Result<MatchEventProcessing>? earlierResult = null;
        laterUseCases.UnitOfWork.BeforeFirstSave = async () =>
            earlierResult = await earlierUseCases.ProcessMatchEvent(Source(), new RecordingPublisher()).ExecuteAsync(message, Ct);

        var exception = await Should.ThrowAsync<DbUpdateException>(
            () => laterUseCases.ProcessMatchEvent(Source(), new RecordingPublisher()).ExecuteAsync(message, Ct));

        // 最初のエラーは答え合わせの結果の主キー（既定の名前。409 にする一覧にはない）
        exception.ShouldNotBeOfType<DbUpdateConcurrencyException>();
        var sql = exception.InnerException.ShouldBeOfType<SqlException>();
        sql.Number.ShouldBe(RawSql.DuplicateKeyInUniqueConstraint);
        sql.Errors[0].Message.ShouldContain("'PK_Evaluations'");
        earlierResult.ShouldNotBeNull().Value.Evaluation.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        (await CountAsync("SELECT COUNT(*) FROM ProcessedMessages WHERE MessageId = @id", message.MessageId)).ShouldBe(1);

        // 先の処理の答え合わせは保存されている（答え合わせし直すと「変わらない」）。届き直したメッセージは、保存せずに処理済みとして扱われる
        await using var after = database.CreateScope();
        var afterUseCases = new ModelUseCases(after, data.Settings, clock);
        (await afterUseCases.EvaluateMatches.ExecuteAsync(Ct)).Value.Outcome.ShouldBe(StageOutcome.Unchanged);
        (await afterUseCases.ProcessMatchEvent(Source(), new RecordingPublisher()).ExecuteAsync(message, Ct)).Value.Outcome
            .ShouldBe(MatchEventOutcome.AlreadyProcessed);
        afterUseCases.UnitOfWork.SaveCount.ShouldBe(0);
    }

    // 取得元は呼ばれない（RatingsRecalculated は取り込まない）
    private static StubMatchResultSource Source() => new(TestData.NewSource()) { FailIfCalled = true };

    private async Task<int> CountAsync(string sql, object id) =>
        (int)(await RawSql.ScalarAsync(database, sql, new SqlParameter("@id", id)))!;
}
