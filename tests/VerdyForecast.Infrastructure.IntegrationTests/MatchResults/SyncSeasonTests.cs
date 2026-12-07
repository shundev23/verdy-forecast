using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.MatchResults;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.MatchResults;

/// <summary>
/// シーズンの取り込みと計算し直し（SyncSeason）を、本物の DB で動かす（作業指示書 3-2c、「4-1c で決めたこと」）。取り込みと、レーティング、
/// 予想、答え合わせの変更を1回で保存すること、同じシーズンをもう一度取り込むと、DB から読み戻した値で計算し直して、どの段階も「変わらない」
/// （何も保存しない）になることを確かめる。取得元は作り物。これらのユースケースは、DB のすべての試合とバージョンを読むので、このクラスはこのテストだけにする。
/// </summary>
public class SyncSeasonTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static readonly Season _past = Season.Create("2025").Value;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PastSeasonThenCurrentSeasonThenBothAgain_SavesOnlyWhenSomethingChanged()
    {
        var source = new StubMatchResultSource(TestData.NewSource());
        var verdy = source.Team("verdy", "ヴェルディ");
        var a = source.Team("a", "A");
        var b = source.Team("b", "B");
        source.Matches.Add(source.Finished("2025-1", _past, new DateTimeOffset(2025, 3, 1, 5, 0, 0, TimeSpan.Zero), verdy, a, 2, 1));
        source.Matches.Add(source.Finished("2025-2", _past, new DateTimeOffset(2025, 4, 5, 5, 0, 0, TimeSpan.Zero), b, verdy, 1, 1));
        source.Matches.Add(source.Finished("2025-3", _past, new DateTimeOffset(2025, 5, 10, 5, 0, 0, TimeSpan.Zero), a, b, 0, 3));
        source.Matches.Add(source.Scheduled("2026-27-1", TestData.Season, TestData.Kickoff, verdy, b));
        await ModelData.InsertNewVersionAsync(database);
        var settings = new VerdyTeamSettings(verdy.Id);
        var clock = new FakeTimeProvider(TestData.BeforeKickoff);

        // 過去のシーズン: 取り込み、レーティング、答え合わせが変わる（次の試合はまだないので、予想は作らない）。1回で保存する
        var past = await SyncAsync(source, settings, clock, _past);
        (past.Result.Value.Import.Outcome, past.Result.Value.Import.AddedTeams, past.Result.Value.Import.AddedMatches).ShouldBe((StageOutcome.Changed, 3, 3));
        Outcomes(past.Result).ShouldBe((StageOutcome.Changed, StageOutcome.Skipped, StageOutcome.Changed));
        past.Result.Value.Forecast.ShouldNotBeNull().SkipReason.ShouldBe(ForecastSkipReason.NoUpcomingMatch);
        past.Saves.ShouldBe(1);

        // 今のシーズン: 次の試合を取り込み、その予想を作る。レーティングと答え合わせは、読み戻した値と同じなので置き換えない
        clock.Advance(TimeSpan.FromMinutes(1));
        var current = await SyncAsync(source, settings, clock, TestData.Season);
        (current.Result.Value.Import.Outcome, current.Result.Value.Import.AddedMatches).ShouldBe((StageOutcome.Changed, 1));
        Outcomes(current.Result).ShouldBe((StageOutcome.Unchanged, StageOutcome.Changed, StageOutcome.Unchanged));
        current.Saves.ShouldBe(1);

        // どちらのシーズンも、もう一度: どの段階も変わらず、何も保存しない
        foreach (var season in new[] { TestData.Season, _past })
        {
            clock.Advance(TimeSpan.FromMinutes(1));
            var again = await SyncAsync(source, settings, clock, season);
            again.Result.Value.Import.Outcome.ShouldBe(StageOutcome.Unchanged);
            Outcomes(again.Result).ShouldBe((StageOutcome.Unchanged, StageOutcome.Unchanged, StageOutcome.Unchanged));
            again.Saves.ShouldBe(0);
        }
    }

    private static (StageOutcome Ratings, StageOutcome Forecast, StageOutcome Evaluation) Outcomes(Result<SeasonSync> result) =>
        (result.Value.Ratings.ShouldNotBeNull().Outcome, result.Value.Forecast.ShouldNotBeNull().Outcome, result.Value.Evaluation.ShouldNotBeNull().Outcome);

    // 1回の実行を、1つのスコープで動かす。保存の回数を返し、保存していない変更が残っていないことも確かめる
    private async Task<(Result<SeasonSync> Result, int Saves)> SyncAsync(StubMatchResultSource source, VerdyTeamSettings settings, TimeProvider clock, Season season)
    {
        await using var scope = database.CreateScope();
        var useCases = new ModelUseCases(scope, settings, clock);
        var result = await useCases.SyncSeason(source).ExecuteAsync(season, Ct);
        (await useCases.SaveLeftOverChangesAsync()).ShouldBe(0);
        return (result, useCases.UnitOfWork.SaveCount);
    }
}
