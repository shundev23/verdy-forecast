using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// モデルの予想のリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか（作業指示書の「4-1c で決めたこと」）。
/// double を丸めずに保存して同じビットで読み戻すこと（予想を作り直したときに、読み戻した値と比べて「変わらない」にするため）、
/// スコアの分布を 121 の数の JSON の配列で持つこと、並びの順（作った日時の順で、同じなら足した順）、保存前の予想も返すことを確かめる。
/// </summary>
public class ForecastRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Added_IsReadBackWithTheSameValues()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var forecast = ModelData.NewForecast(matches[0], version, TestData.BeforeKickoff);
        await AddAndSaveAsync(forecast);

        await using var scope = database.CreateScope();
        var read = await Forecasts(scope).ListByMatchAsync(matches[0], Ct);

        read.ShouldHaveSingleItem().ShouldMatch(forecast);
    }

    [Fact]
    public async Task Added_StoresTheOutcomeProbabilitiesForHandWrittenSql()
    {
        // 勝ち・分け・負けの確率の列は、読み戻しには使わない（分布から計算し直す）。手で流す SQL（評価手順書 9 章）のために、
        // Domain が分布から出した値を、そのまま入れる
        var version = await ModelData.InsertNewVersionAsync(database);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var forecast = ModelData.NewForecast(matches[0], version, TestData.BeforeKickoff);
        await AddAndSaveAsync(forecast);

        (await ColumnAsync<double>("HomeWinProbability", matches[0])).ShouldBeBitIdentical(forecast.Outcomes.HomeWin, "HomeWinProbability");
        (await ColumnAsync<double>("DrawProbability", matches[0])).ShouldBeBitIdentical(forecast.Outcomes.Draw, "DrawProbability");
        (await ColumnAsync<double>("AwayWinProbability", matches[0])).ShouldBeBitIdentical(forecast.Outcomes.AwayWin, "AwayWinProbability");
        (await ColumnAsync<string>("EloStartSeason", matches[0])).ShouldBe("2025");
        forecast.Outcomes.HomeWin.ShouldNotBe(forecast.Outcomes.AwayWin);
    }

    [Fact]
    public async Task ScoreDistribution_IsAJsonArrayOf121NumbersReadBackBitForBit()
    {
        // 10進では丸めないと書けない値、いちばん小さい非正規化数、いちばん大きい非正規化数、0 と -0 も、同じビットで読み戻す
        double[] special = [double.Epsilon, Math.BitDecrement(2.2250738585072014E-308), 0.0, -0.0, 0.1 + 0.2, 1.0 / 3.0, Math.BitIncrement(0.07)];
        var rest = (1.0 - special.Sum()) / (121 - special.Length);
        double[] cells = [.. special, .. Enumerable.Repeat(rest, 121 - special.Length)];
        var version = await ModelData.InsertNewVersionAsync(database);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var forecast = ModelData.NewForecast(matches[0], version, TestData.BeforeKickoff, ScoreDistribution.Restore(cells).Value);
        await AddAndSaveAsync(forecast);

        await using var scope = database.CreateScope();
        (await Forecasts(scope).ListByMatchAsync(matches[0], Ct)).ShouldHaveSingleItem().ShouldMatch(forecast);
        (await RawSql.ScalarAsync(
            database,
            "SELECT COUNT(*) FROM Forecasts f CROSS APPLY OPENJSON(f.ScoreDistribution) cell WHERE f.MatchId = @matchId AND cell.type = 2",
            new SqlParameter("@matchId", matches[0].Value))).ShouldBe(121);
    }

    [Fact]
    public async Task ListByMatchAsync_ReturnsByCreatedAtThenAddOrder_BeforeAndAfterSaving()
    {
        // 足した順（ID の順）とも、バージョンの名前の順とも違う並びにする。同じ日時なら足した順（名前が後のものを先に足した組と、前のものを先に足した組）
        var early = TestData.BeforeKickoff;
        var late = TestData.BeforeKickoff.AddTicks(1);
        var nameA = await ModelData.InsertNewVersionAsync(database);
        var nameB = TestData.NameOf("z" + nameA.Value);
        await ModelData.InsertVersionAsync(database, nameB.Value);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var lateB = ModelData.NewForecast(matches[0], nameB, late);
        var earlyA = ModelData.NewForecast(matches[0], nameA, early);
        var lateA = ModelData.NewForecast(matches[0], nameA, late);
        var earlyB = ModelData.NewForecast(matches[0], nameB, early);
        await AddAndSaveAsync(lateB);
        await AddAndSaveAsync(earlyA);
        await AddAndSaveAsync(lateA);

        await using (var scope = database.CreateScope())
        {
            await Forecasts(scope).AddAsync(earlyB, Ct);

            ShouldBeInOrder(await Forecasts(scope).ListByMatchAsync(matches[0], Ct), earlyA, earlyB, lateB, lateA);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        ShouldBeInOrder(await Forecasts(other).ListByMatchAsync(matches[0], Ct), earlyA, earlyB, lateB, lateA);
    }

    [Fact]
    public async Task ListByMatchAsync_ReturnsOnlyThatMatch_EvenWhenAnotherMatchIsTracked()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff, TestData.Kickoff.AddDays(7));
        var first = ModelData.NewForecast(matches[0], version, TestData.BeforeKickoff);
        await AddAndSaveAsync(first);
        await AddAndSaveAsync(ModelData.NewForecast(matches[1], version, TestData.BeforeKickoff));

        // もう1つの試合の予想を、変更の追跡に入れておく（読んだものと、足した保存前のもの）
        await using var scope = database.CreateScope();
        (await Forecasts(scope).ListByMatchAsync(matches[1], Ct)).Count.ShouldBe(1);
        await Forecasts(scope).AddAsync(ModelData.NewForecast(matches[1], version, TestData.BeforeKickoff.AddMinutes(1)), Ct);

        (await Forecasts(scope).ListByMatchAsync(matches[0], Ct)).ShouldHaveSingleItem().ShouldMatch(first);
        (await Forecasts(scope).ListByMatchAsync(matches[1], Ct)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task ListByMatchAsync_NoForecast_IsEmpty()
    {
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        await using var scope = database.CreateScope();

        (await Forecasts(scope).ListByMatchAsync(matches[0], Ct)).ShouldBeEmpty();
    }

    private static IForecastRepository Forecasts(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IForecastRepository>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private static void ShouldBeInOrder(IReadOnlyList<Forecast> actual, params Forecast[] expected)
    {
        actual.Count.ShouldBe(expected.Length);
        foreach (var (read, added) in actual.Zip(expected))
        {
            read.ShouldMatch(added);
        }
    }

    private async Task AddAndSaveAsync(Forecast forecast)
    {
        await using var scope = database.CreateScope();
        await Forecasts(scope).AddAsync(forecast, Ct);
        await UnitOfWork(scope).SaveChangesAsync(Ct);
    }

    // 試合の予想が1つのときの、1つの列の値。列の名前は、テストの中の決まった文字列だけを渡す
    private async Task<T> ColumnAsync<T>(string column, MatchId matchId) =>
        (T)(await RawSql.ScalarAsync(database, $"SELECT {column} FROM Forecasts WHERE MatchId = @matchId", new SqlParameter("@matchId", matchId.Value)))!;
}
