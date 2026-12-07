using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.PostMatch;
using VerdyForecast.Domain.Common;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.PostMatch;

/// <summary>
/// 試合後の処理のメッセージ（ProcessMatchEvent）を、本物の DB で動かす（作業指示書 3-2c-2、脅威モデルの T21）。
/// ResultImported は、レーティングと予想の段階の変更と処理済みの記録を1回で保存してから、次のメッセージを送る。同じメッセージが届き直したら、
/// 処理はせず、保存もせずに、次のメッセージを同じ ID で送り直す。RatingsRecalculated は、答え合わせの段階を同じように保存する。
/// これらのユースケースは、DB のすべての試合とバージョンを読むので、このクラスはこのテストだけにする。
/// </summary>
public class ResultImportedTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ResultImportedThenAgainThenRatingsRecalculated_SavesOnceEachAndSendsTheNextMessage()
    {
        var data = await ModelData.SaveTwoSeasonsAsync(database);
        await ModelData.InsertNewVersionAsync(database);
        var clock = new FakeTimeProvider(TestData.BeforeKickoff);
        var message = new MatchEventMessage(Guid.NewGuid(), MatchEventType.ResultImported, data.Finished[1], TestData.BeforeKickoff.AddHours(-1));

        // 送るときには、処理済みの記録が、もう保存されている（別の接続から見える）
        var publisher = new RecordingPublisher(async sent =>
            (await RawSql.ScalarAsync(database, "SELECT COUNT(*) FROM ProcessedMessages WHERE MessageId = @id", new SqlParameter("@id", message.MessageId)))
                .ShouldBe(1));
        var first = await ProcessAsync(data, clock, message, publisher);

        first.Result.Value.Outcome.ShouldBe(MatchEventOutcome.Processed);
        (first.Result.Value.Ratings.ShouldNotBeNull().Outcome, first.Result.Value.Forecast.ShouldNotBeNull().Outcome)
            .ShouldBe((StageOutcome.Changed, StageOutcome.Changed));
        first.Saves.ShouldBe(1);
        var sent = first.Result.Value.Sent.ShouldNotBeNull();
        (sent.Type, sent.MatchId).ShouldBe((MatchEventType.RatingsRecalculated, data.Finished[1]));
        publisher.Published.ShouldBe([sent]);

        // 届き直した: 処理済みなので、保存せずに、同じ ID の次のメッセージを送り直す
        clock.Advance(TimeSpan.FromMinutes(1));
        var again = await ProcessAsync(data, clock, message, new RecordingPublisher());

        again.Result.Value.Outcome.ShouldBe(MatchEventOutcome.AlreadyProcessed);
        again.Result.Value.Sent.ShouldNotBeNull().MessageId.ShouldBe(sent.MessageId);
        again.Saves.ShouldBe(0);

        // 次の段階（RatingsRecalculated）: 答え合わせの段階と処理済みの記録を1回で保存し、次のメッセージはない
        clock.Advance(TimeSpan.FromMinutes(1));
        var evaluated = await ProcessAsync(data, clock, sent, new RecordingPublisher());

        evaluated.Result.Value.Outcome.ShouldBe(MatchEventOutcome.Processed);
        evaluated.Result.Value.Evaluation.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        (evaluated.Result.Value.Sent, evaluated.Saves).ShouldBe((null, 1));
    }

    // 1回の処理を、1つのスコープで動かす。保存の回数を返し、保存していない変更が残っていないことも確かめる。取得元は呼ばれない
    private async Task<(Result<MatchEventProcessing> Result, int Saves)> ProcessAsync(
        TwoSeasons data,
        TimeProvider clock,
        MatchEventMessage message,
        RecordingPublisher publisher)
    {
        await using var scope = database.CreateScope();
        var useCases = new ModelUseCases(scope, data.Settings, clock);
        var source = new StubMatchResultSource(TestData.NewSource()) { FailIfCalled = true };
        var result = await useCases.ProcessMatchEvent(source, publisher).ExecuteAsync(message, Ct);
        (await useCases.SaveLeftOverChangesAsync()).ShouldBe(0);
        return (result, useCases.UnitOfWork.SaveCount);
    }
}
