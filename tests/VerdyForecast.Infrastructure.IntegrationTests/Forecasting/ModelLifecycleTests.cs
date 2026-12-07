using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Forecasting;

/// <summary>
/// モデルの予想から答え合わせまでのユースケースを、本物の DB で動かす（作業指示書の「4-1c で決めたこと」）。予想を見せる（その場で作って、
/// 見せた記録と一緒に1回で保存する）、予想を作り直す、レーティングを計算し直す、答え合わせをする、のそれぞれで、DB から読み戻した値で
/// 計算し直すと「変わらない」（何も保存しない）になることを確かめる。最後に、評価手順書 9.4 の形の SQL が、答え合わせに使った予想を見つける。
/// これらのユースケースは、DB のすべての試合とバージョンを読むので、このクラスはこのテストだけにする（ほかのテストのデータが混ざらないように）。
/// </summary>
public class ModelLifecycleTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RevealUpdateRecalculateAndEvaluate_RecomputingFromWhatWasReadBackChangesNothing()
    {
        var data = await ModelData.SaveTwoSeasonsAsync(database);
        var version = ModelData.NewVersionName();
        await ModelData.InsertVersionAsync(database, version.Value, beatsBaselines: false);
        var kickoff = TestData.Kickoff;

        // キックオフの3時間前より後に作るので、材料の時点（キックオフの3時間前）と、作った日時が違う値になる
        var revealedAt = kickoff.AddHours(-2).AddTicks(7654321);
        var clock = new FakeTimeProvider(revealedAt.AddMinutes(-10));
        (await RunAsync(data, clock, u => u.SaveMyPrediction.ExecuteAsync(new SaveMyPredictionCommand(data.Next, TeamOutcome.Win, 2, 1, 50, 30, 20), Ct)))
            .Result.Value.ShouldBe(SaveKind.Created);
        clock.SetUtcNow(revealedAt);

        // 見せる（1回目）: 予想がまだないので、その場で作り、見せた記録と一緒に1回で保存する
        var first = await RunAsync(data, clock, u => u.RevealModelForecast.ExecuteAsync(data.Next, Ct));
        var revealed = first.Result.Value.Forecast.ShouldNotBeNull();
        (revealed.IsReferenceOnly, revealed.IsBurnIn, revealed.ModelVersionName).ShouldBe((true, false, version));
        revealed.CreatedAt.ShouldBeExactly(revealedAt, "CreatedAt");
        revealed.DataAsOf.ShouldBeExactly(kickoff.AddHours(-3), "DataAsOf");
        revealed.ModelRevealedAt.ShouldBe(revealedAt);
        first.Saves.ShouldBe(1);
        (await ForecastCountAsync(data.Next)).ShouldBe(1);
        var stored = (await ReadForecastsAsync(data.Next)).ShouldHaveSingleItem();
        stored.HomeRatingBefore.ShouldNotBe(1500);
        stored.AwayRatingBefore.ShouldNotBe(1500);
        stored.HomeRatingBefore.ShouldNotBe(stored.AwayRatingBefore);

        // 見せる（2回目）: 保存した予想を、同じ値で見せる。何も保存しない
        clock.Advance(TimeSpan.FromMinutes(1));
        var second = await RunAsync(data, clock, u => u.RevealModelForecast.ExecuteAsync(data.Next, Ct));
        var again = second.Result.Value.Forecast.ShouldNotBeNull();
        (again with { TopScores = revealed.TopScores }).ShouldBe(revealed);
        again.TopScores.ShouldBe(revealed.TopScores);
        second.Saves.ShouldBe(0);
        (await ForecastCountAsync(data.Next)).ShouldBe(1);

        // 自分の予想を、キックオフ前に変える（見る前の写しは 2-1 の勝ちのまま）
        clock.Advance(TimeSpan.FromMinutes(1));
        (await RunAsync(data, clock, u => u.SaveMyPrediction.ExecuteAsync(new SaveMyPredictionCommand(data.Next, TeamOutcome.Draw, 1, 1, null, null, null), Ct)))
            .Result.Value.ShouldBe(SaveKind.Changed);

        // 予想を作り直す: 材料が同じなので、足さない
        clock.Advance(TimeSpan.FromMinutes(1));
        var update = await RunAsync(data, clock, u => u.UpdateForecast.ExecuteAsync(Ct));
        update.Result.Value.Outcome.ShouldBe(StageOutcome.Unchanged);
        update.Result.Value.Forecast.ShouldNotBeNull().ShouldMatch(stored);
        update.Saves.ShouldBe(0);

        // 試合が 1-1 で終わる
        clock.SetUtcNow(kickoff.AddHours(2));
        await RecordResultAsync(data.Next, 1, 1);
        clock.SetUtcNow(kickoff.AddHours(4));

        // レーティングを計算し直す: 1回目は置き換え、2回目は読み戻した値と同じなので置き換えない
        var ratings = await RunAsync(data, clock, u => u.RecalculateRatings.ExecuteAsync(Ct));
        (ratings.Result.Value.Outcome, ratings.Saves).ShouldBe((StageOutcome.Changed, 1));
        ratings.Result.Value.ReplacedVersions.ShouldBe([version]);
        var ratingsAgain = await RunAsync(data, clock, u => u.RecalculateRatings.ExecuteAsync(Ct));
        (ratingsAgain.Result.Value.Outcome, ratingsAgain.Saves).ShouldBe((StageOutcome.Unchanged, 0));

        // 答え合わせ: 次の試合は5つの対象すべての行、2025 のヴェルディの試合は一様のベースラインの行。2回目は変わらない
        var evaluation = await RunAsync(data, clock, u => u.EvaluateMatches.ExecuteAsync(Ct));
        (evaluation.Result.Value.Outcome, evaluation.Saves).ShouldBe((StageOutcome.Changed, 1));
        evaluation.Result.Value.ReplacedMatches.ShouldBe([data.Finished[0], data.Finished[1], data.Next]);
        var rows = await ReadEvaluationsAsync(data.Next);
        rows.Select(e => e.Subject).ShouldBe(Enum.GetValues<EvaluationSubject>(), ignoreOrder: true);
        var used = rows.Single(e => e.Subject == EvaluationSubject.Model).Forecast.ShouldNotBeNull();
        used.ModelVersionName.ShouldBe(version);
        used.CreatedAt.ShouldBeExactly(stored.CreatedAt, "UsedForecast.CreatedAt");
        used.DataAsOf.ShouldBeExactly(stored.DataAsOf, "UsedForecast.DataAsOf");
        var evaluationAgain = await RunAsync(data, clock, u => u.EvaluateMatches.ExecuteAsync(Ct));
        (evaluationAgain.Result.Value.Outcome, evaluationAgain.Saves).ShouldBe((StageOutcome.Unchanged, 0));

        // 評価手順書 9.4 の形の SQL: モデルの行の「使った予想」が Forecasts の行と一致し、作った日時と材料の時点がキックオフより前で、
        // 慣らしのシーズンの予想ではない（シーズンの列どうしを比べられる照合順序であることも、ここで確かめる）
        (await RawSql.ScalarAsync(database, """
            SELECT COUNT(*)
            FROM Evaluations e
            JOIN Forecasts f ON f.MatchId = e.MatchId AND f.ModelVersionName = e.ModelVersionName
                AND f.CreatedAt = e.ForecastCreatedAt AND f.DataAsOf = e.ForecastDataAsOf
            JOIN Matches m ON m.Id = e.MatchId
            WHERE e.Subject = N'Model' AND f.EloStartSeason <> m.Season AND f.CreatedAt < m.Kickoff AND f.DataAsOf < m.Kickoff
            """)).ShouldBe(1);
        (await RawSql.ScalarAsync(database, "SELECT COUNT(*) FROM Evaluations WHERE Subject = N'Model'")).ShouldBe(1);
    }

    // 1回の実行を、1つのスコープで動かす。保存の回数を返し、保存していない変更が残っていないことも確かめる
    private async Task<(T Result, int Saves)> RunAsync<T>(TwoSeasons data, TimeProvider clock, Func<ModelUseCases, Task<T>> run)
    {
        await using var scope = database.CreateScope();
        var useCases = new ModelUseCases(scope, data.Settings, clock);
        var result = await run(useCases);
        (await useCases.SaveLeftOverChangesAsync()).ShouldBe(0);
        return (result, useCases.UnitOfWork.SaveCount);
    }

    private async Task RecordResultAsync(MatchId matchId, int homeGoals, int awayGoals)
    {
        await using var scope = database.CreateScope();
        var match = (await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(matchId, Ct)).ShouldNotBeNull();
        match.RecordResult(Score.Create(homeGoals, awayGoals).Value).IsSuccess.ShouldBeTrue();
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    }

    private async Task<IReadOnlyList<Forecast>> ReadForecastsAsync(MatchId matchId)
    {
        await using var scope = database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IForecastRepository>().ListByMatchAsync(matchId, Ct);
    }

    private async Task<List<MatchEvaluation>> ReadEvaluationsAsync(MatchId matchId)
    {
        await using var scope = database.CreateScope();
        return [.. (await scope.ServiceProvider.GetRequiredService<IEvaluationRepository>().ListAsync(Ct)).Where(e => e.MatchId == matchId)];
    }

    private async Task<int> ForecastCountAsync(MatchId matchId) =>
        (int)(await RawSql.ScalarAsync(database, "SELECT COUNT(*) FROM Forecasts WHERE MatchId = @matchId", new SqlParameter("@matchId", matchId.Value)))!;
}
