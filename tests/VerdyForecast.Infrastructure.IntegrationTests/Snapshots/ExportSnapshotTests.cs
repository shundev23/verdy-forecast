using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Snapshots;

/// <summary>
/// 学習用のスナップショットの書き出し（作業指示書 4-2b）を、本物の DB と Azurite で動かす。予想を入れ、モデルの予想を見てから予想を変え、試合が終わって
/// 答え合わせとレビューをしたあとに書き出すと、表ごとの CSV が Blob に、ファイルの記録が SnapshotRecords に残り、DB のほかの表は何も変わらない。
/// 書き出しは DB のすべての試合を読むので、このクラスはこのテストだけにする（ほかのテストのデータが混ざらないように）。
/// </summary>
public class ExportSnapshotTests(TestDatabase database, AzuriteStorage storage) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Export_AfterPredictRevealFinishEvaluateAndReview_WritesTheFinishedMatchesAndRecordsTheFiles()
    {
        var data = await ModelData.SaveTwoSeasonsAsync(database);
        await ModelData.InsertVersionAsync(database, ModelData.NewVersionName().Value, beatsBaselines: false);
        var (_, _, later) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff.AddDays(7));
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward, Position.Defender);
        var tags = await TestData.SaveTagsAsync(database, 1);
        var kickoff = TestData.Kickoff;

        // 勝ち 2-1 を入れ、モデルの予想を見てから、引き分け 1-1 に変える。試合は 2-1 で終わる
        var clock = new FakeTimeProvider(kickoff.AddHours(-3));
        await RunAsync(data, clock, u => u.SaveMyPrediction.ExecuteAsync(new SaveMyPredictionCommand(data.Next, TeamOutcome.Win, 2, 1, null, null, null), Ct));
        clock.Advance(TimeSpan.FromMinutes(30));
        (await RunAsync(data, clock, u => u.RevealModelForecast.ExecuteAsync(data.Next, Ct))).Value.Forecast.ShouldNotBeNull();
        clock.Advance(TimeSpan.FromMinutes(30));
        await RunAsync(data, clock, u => u.SaveMyPrediction.ExecuteAsync(new SaveMyPredictionCommand(data.Next, TeamOutcome.Draw, 1, 1, null, null, null), Ct));
        clock.SetUtcNow(kickoff.AddHours(2));
        await RecordResultAsync(data.Next, 2, 1);
        (await RunAsync(data, clock, u => u.EvaluateMatches.ExecuteAsync(Ct))).IsSuccess.ShouldBeTrue();
        await SaveReviewAsync(data.Next, players, tags[0]);

        clock.SetUtcNow(kickoff.AddHours(4));
        var result = await RunAsync(data, clock, u => u.ExportSnapshot.ExecuteAsync(Ct));

        // 名前は、書き出した日時（キックオフの4時間後。ミリ秒まで）
        var record = result.Value;
        record.Name.ShouldBe("20261205T090000123Z");
        record.Files.Select(f => f.Rows).ShouldBe([4, 1, 121, 2, 7, 2, 1, 2]);

        // 試合は、終わった試合だけ（2025 の3試合と、終わった次の試合。1週間後の予定の試合は入らない）
        var matches = await LinesAsync(record, "matches");
        matches[1..].Select(line => line.Split(',')[0]).ShouldBe(data.Finished.Append(data.Next).Select(id => id.Value.ToString(CultureInfo.InvariantCulture)));
        matches.ShouldNotContain(line => line.StartsWith(later[0].Value + ",", StringComparison.Ordinal));
        var opponent = await OpponentOfAsync(data.Next);
        matches[^1].ShouldBe($"{data.Next.Value},2026-27,2026-12-05T05:00:00.1234567Z,{data.Verdy.Value},ヴェルディ,{opponent.Value},B,2,1,false,home");

        // 自分の予想は、見る前（勝ち 2-1）と最後（引き分け 1-1）
        var predictions = await LinesAsync(record, "my_predictions");
        predictions[1].ShouldStartWith($"{data.Next.Value},before_model_reveal,win,2,1,,,,");
        predictions[2].ShouldStartWith($"{data.Next.Value},final,draw,1,1,,,,");

        var reviews = await LinesAsync(record, "player_reviews");
        reviews[1..].ShouldBe(
        [
            $"{data.Next.Value},{players[0].Value},選手1,forward,90,1,0,0,false,0,,7.5,manual",
            $"{data.Next.Value},{players[1].Value},選手2,defender,60,0,0,1,false,0,,,",
        ]);

        // メモの本文は、どのファイルにも入らない
        foreach (var file in record.Files)
        {
            Encoding.UTF8.GetString(await DownloadAsync(file.Location)).ShouldNotContain("書き出さないメモ");
        }

        // ファイルごとの記録が残る
        await using var scope = database.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().SnapshotRecords.AsNoTracking()
            .Where(r => r.Name == record.Name)
            .OrderBy(r => r.Id)
            .ToListAsync(Ct);
        rows.Select(r => (r.Location, r.Sha256, r.Rows)).ShouldBe(record.Files.Select(f => (f.Location, f.Sha256, f.Rows)));
    }

    // 1回の実行を、1つのスコープで動かす。書き出しを含めて、保存していない変更が残っていないことも確かめる
    private async Task<T> RunAsync<T>(TwoSeasons data, TimeProvider clock, Func<ModelUseCases, Task<T>> run)
    {
        await using var scope = database.CreateScope();
        var useCases = new ModelUseCases(scope, data.Settings, clock);
        var result = await run(useCases);
        (await useCases.SaveLeftOverChangesAsync()).ShouldBe(0);
        return result;
    }

    // 次の試合の相手（アウェイのチーム。ModelData の B）
    private async Task<Domain.Teams.TeamId> OpponentOfAsync(MatchId matchId)
    {
        await using var scope = database.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(matchId, Ct)).ShouldNotBeNull().AwayTeamId;
    }

    private async Task RecordResultAsync(MatchId matchId, int homeGoals, int awayGoals)
    {
        await using var scope = database.CreateScope();
        var match = (await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(matchId, Ct)).ShouldNotBeNull();
        match.RecordResult(Score.Create(homeGoals, awayGoals).Value).IsSuccess.ShouldBeTrue();
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    }

    private async Task SaveReviewAsync(MatchId matchId, PlayerId[] players, Domain.Tags.TagId tag)
    {
        await using var scope = database.CreateScope();
        var review = MatchReview.Start(matchId);
        review.RecordAppearance(PlayerAppearance.Create(players[0], 90, 1, 0, 0, false, 0).Value);
        review.RecordAppearance(PlayerAppearance.Create(players[1], 60, 0, 0, 1, false, 0).Value);
        review.RateFinal(players[0], RatingScore.Create(7.5m).Value).IsSuccess.ShouldBeTrue();
        review.ChooseMvp(players[0]).IsSuccess.ShouldBeTrue();
        review.AddTag(tag, TagSource.Manual);
        review.UpdateMemo(ReviewMemo.Create("書き出さないメモ").Value);
        review.UpdateStats(MatchStats.Create(TeamMatchStats.Create(55, 12, 5, 6, 110.5m, 150).Value, TeamMatchStats.Empty).Value);
        await scope.ServiceProvider.GetRequiredService<IMatchReviewRepository>().AddAsync(review, Ct);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    }

    private async Task<string[]> LinesAsync(SnapshotRecord record, string table)
    {
        var text = Encoding.UTF8.GetString(await DownloadAsync(record.Files.Single(f => f.Location.EndsWith("/" + table + ".csv", StringComparison.Ordinal)).Location));
        return text.Split("\r\n")[..^1];
    }

    private async Task<byte[]> DownloadAsync(string location) =>
        (await storage.SnapshotContainer.GetBlobClient(location["snapshots/".Length..]).DownloadContentAsync(Ct)).Value.Content.ToArray();
}
