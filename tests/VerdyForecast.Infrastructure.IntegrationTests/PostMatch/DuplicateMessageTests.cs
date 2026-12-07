using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.PostMatch;
using VerdyForecast.Domain.Common;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.PostMatch;

/// <summary>
/// 同じメッセージを、2つの処理が同時に処理したとき（作業指示書の「4-1c で決めたこと」の④、IProcessedMessageStore の約束）。
/// どちらも「処理済みでない」と見て処理を進めると、あとの保存が処理済みの記録の主キーで 409 になり、その処理の書き込み（予想）ごと巻き戻る
/// （ResultImported では、予想の行は ID が別なのでぶつからない。答え合わせの段階で、どちらも新しい答え合わせの行を足したときは、その行が先にぶつかって 500 になる。
/// DuplicateRatingsRecalculatedTests）。
/// 失敗した側は次のメッセージを送らない（キューから届き直したときに、処理済みとして扱われる）。
/// これらのユースケースは、DB のすべての試合とバージョンを読むので、このクラスはこのテストだけにする。
/// </summary>
public class DuplicateMessageTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SameMessageProcessedTwiceAtOnce_LaterSaveIsChangeConflictAndWritesNothing()
    {
        var data = await ModelData.SaveTwoSeasonsAsync(database);
        await ModelData.InsertNewVersionAsync(database);
        var clock = new FakeTimeProvider(TestData.BeforeKickoff);
        var message = new MatchEventMessage(Guid.NewGuid(), MatchEventType.ResultImported, data.Finished[1], TestData.BeforeKickoff.AddHours(-1));

        // レーティングは先に保存しておく（どちらの処理でも「変わらない」にして、ぶつかるのを処理済みの記録だけにするため）
        await using (var scope = database.CreateScope())
        {
            (await new ModelUseCases(scope, data.Settings, clock).RecalculateRatings.ExecuteAsync(Ct)).Value.Outcome.ShouldBe(StageOutcome.Changed);
        }

        // あとの処理の保存の直前に、先の処理を最後まで動かす（どちらも、相手の保存の前に「処理済みでない」と見る）
        await using var earlier = database.CreateScope();
        await using var later = database.CreateScope();
        var earlierPublisher = new RecordingPublisher();
        var laterPublisher = new RecordingPublisher();
        var earlierUseCases = new ModelUseCases(earlier, data.Settings, clock);
        var laterUseCases = new ModelUseCases(later, data.Settings, clock);
        Result<MatchEventProcessing>? earlierResult = null;
        laterUseCases.UnitOfWork.BeforeFirstSave = async () =>
            earlierResult = await earlierUseCases.ProcessMatchEvent(Source(), earlierPublisher).ExecuteAsync(message, Ct);

        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => laterUseCases.ProcessMatchEvent(Source(), laterPublisher).ExecuteAsync(message, Ct));

        (conflict.Error, conflict.SqlErrorNumber).ShouldBe((ApplicationErrors.ChangeConflict, (int?)RawSql.DuplicateKeyInUniqueConstraint));
        earlierResult.ShouldNotBeNull().Value.Ratings.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Unchanged);
        earlierResult.Value.Forecast.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        earlierPublisher.Published.Count.ShouldBe(1);
        laterPublisher.Published.ShouldBeEmpty();
        (await CountAsync("SELECT COUNT(*) FROM Forecasts WHERE MatchId = @id", data.Next.Value)).ShouldBe(1);
        (await CountAsync("SELECT COUNT(*) FROM ProcessedMessages WHERE MessageId = @id", message.MessageId)).ShouldBe(1);
    }

    // 取得元は呼ばれない（ResultImported は取り込まない）
    private static StubMatchResultSource Source() => new(TestData.NewSource()) { FailIfCalled = true };

    private async Task<int> CountAsync(string sql, object id) =>
        (int)(await RawSql.ScalarAsync(database, sql, new SqlParameter("@id", id)))!;
}
