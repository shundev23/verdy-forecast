using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Forecasting;

/// <summary>
/// 予想に記録する、Elo の計算を始めたシーズンと、慣らしのシーズンの予想の判定（作業指示書 D4、3-2b-3）。
/// 日程は ForecastScenario（2024年と2025年。予想するのは 2025年の試合）。
/// </summary>
public class ForecastBurnInTests
{
    [Fact]
    public void Create_WithPreviousSeason_RecordsPreviousSeasonAndIsNotBurnIn()
    {
        var scenario = ForecastScenario.Create();

        var forecast = Forecast(scenario.Target, scenario.History);

        forecast.EloStartSeason.ShouldBe(Make.SeasonOf("2024"));
        forecast.IsBurnInFor(scenario.Target).ShouldBeFalse();
    }

    [Fact]
    public void Create_OnlyTargetSeason_IsBurnIn()
    {
        var scenario = ForecastScenario.Create();
        var history = scenario.History.Where(m => m.Season == Make.SeasonOf("2025")).ToList();

        var forecast = Forecast(scenario.Target, history);

        forecast.EloStartSeason.ShouldBe(Make.SeasonOf("2025"));
        forecast.IsBurnInFor(scenario.Target).ShouldBeTrue();
    }

    [Fact]
    public void Create_OlderSeasonWithOnlySchedule_IsStillBurnIn()
    {
        // 2024年が日程だけ（結果がない）なら、Elo は全チーム 1500 のまま 2025年に引き継がれるので、2025年から計算を始めたのと同じ
        var scenario = ForecastScenario.Create();
        var history = scenario.History.Where(m => m.Season == Make.SeasonOf("2025")).ToList();
        history.Add(Match.Schedule(Make.SeasonOf("2024"), KickoffTime.From(new DateTimeOffset(2024, 3, 2, 5, 0, 0, TimeSpan.Zero)), ForecastScenario.Team1, ForecastScenario.Team2)
            .ShouldSucceed().WithId(900));

        var forecast = Forecast(scenario.Target, history);

        forecast.EloStartSeason.ShouldBe(Make.SeasonOf("2025"));
        forecast.IsBurnInFor(scenario.Target).ShouldBeTrue();
    }

    [Fact]
    public void IsBurnInFor_AnotherMatch_Throws()
    {
        var scenario = ForecastScenario.Create();
        var forecast = Forecast(scenario.Target, scenario.History);

        Should.Throw<ArgumentException>(() => forecast.IsBurnInFor(scenario.Later[0])).ParamName.ShouldBe("match");
    }

    private static Forecast Forecast(Match target, IReadOnlyCollection<Match> history) =>
        MatchForecaster.Create(target, history, ForecastScenario.Model(), new FakeTimeProvider(ForecastScenario.TargetKickoff.AddDays(-1))).ShouldSucceed();
}
