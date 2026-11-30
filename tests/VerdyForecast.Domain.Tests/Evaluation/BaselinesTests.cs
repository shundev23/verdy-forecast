using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Evaluation;

public class BaselinesTests
{
    [Fact]
    public void Uniform_IsOneThirdEach()
    {
        Baselines.Uniform.HomeWin.ShouldBe(1.0 / 3, 1e-12);
        Baselines.Uniform.Draw.ShouldBe(1.0 / 3, 1e-12);
        Baselines.Uniform.AwayWin.ShouldBe(1.0 / 3, 1e-12);
    }

    [Fact]
    public void LeagueFrequency_PastResults_ReturnsShares()
    {
        var frequency = Baselines.LeagueFrequency([MatchOutcome.HomeWin, MatchOutcome.HomeWin, MatchOutcome.Draw, MatchOutcome.AwayWin]).ShouldSucceed();

        frequency.HomeWin.ShouldBe(0.5, 1e-12);
        frequency.Draw.ShouldBe(0.25, 1e-12);
        frequency.AwayWin.ShouldBe(0.25, 1e-12);
    }

    [Fact]
    public void LeagueFrequency_OneResult_IsCertain()
    {
        var frequency = Baselines.LeagueFrequency([MatchOutcome.Draw]).ShouldSucceed();

        frequency.HomeWin.ShouldBe(0);
        frequency.Draw.ShouldBe(1);
        frequency.AwayWin.ShouldBe(0);
    }

    [Fact]
    public void LeagueFrequency_NoResults_Fails() =>
        Baselines.LeagueFrequency([]).ShouldFailWith(EvaluationErrors.NoPastResults);

    [Fact]
    public void LeagueFrequency_UndefinedResult_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => Baselines.LeagueFrequency([MatchOutcome.Draw, (MatchOutcome)99])).ParamName.ShouldBe("pastResults");

    // ---- そのシーズンの試合に使うリーグ平均の頻度（3-2b-3）。日程は ForecastScenario ----
    // 2024年の結果: ホーム勝ち4、引き分け1、アウェイ勝ち1。2025年の最初の試合は 3月1日 05:00 なので、境目は 3月1日 02:00

    private static readonly DateTimeOffset _cutoff2025 = ForecastScenario.SeasonStart2025.AddHours(-3);

    [Fact]
    public void LeagueFrequencyFor_UsesPreviousSeasonResults()
    {
        var frequency = Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), ForecastScenario.Create().History).ShouldSucceed();

        ShouldBeShares(frequency, 4, 1, 1);
    }

    [Fact]
    public void LeagueFrequencyFor_PreviousSeasonMatchExactlyAtCutoff_IsUsed()
    {
        var scenario = ForecastScenario.Create();
        scenario.AddFinished("2024", _cutoff2025, ForecastScenario.Team1, ForecastScenario.Team2, 0, 1);

        ShouldBeShares(Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), scenario.History).ShouldSucceed(), 4, 1, 2);
    }

    [Fact]
    public void LeagueFrequencyFor_PreviousSeasonMatchOneTickAfterCutoff_IsNotUsed()
    {
        // 日程の誤りで、前のシーズンの試合が、そのシーズンの開幕の3時間前より後にある
        var scenario = ForecastScenario.Create();
        scenario.AddFinished("2024", _cutoff2025.AddTicks(1), ForecastScenario.Team1, ForecastScenario.Team2, 0, 1);

        ShouldBeShares(Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), scenario.History).ShouldSucceed(), 4, 1, 1);
    }

    [Fact]
    public void LeagueFrequencyFor_AfterAddingLaterData_IsExactlyTheSame()
    {
        // データリーケージのテスト（testing.md の手順）。そのシーズンの結果、次のシーズン、境目より後の前のシーズンの試合を足しても変わらない
        var scenario = ForecastScenario.Create();
        var before = Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), scenario.History).ShouldSucceed();

        scenario.Target.RecordResult(Make.ScoreOf(0, 3)).ShouldSucceed();
        scenario.Later.ForEach(m => m.RecordResult(Make.ScoreOf(2, 2)).ShouldSucceed());
        scenario.AddFinished("2026", new(2026, 2, 7, 5, 0, 0, TimeSpan.Zero), ForecastScenario.Team1, ForecastScenario.Team2, 0, 5);
        scenario.AddFinished("2024", new(2025, 3, 29, 5, 0, 0, TimeSpan.Zero), ForecastScenario.Team3, ForecastScenario.Team5, 0, 4);

        Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), scenario.History).ShouldSucceed().ShouldBe(before);
    }

    [Fact]
    public void LeagueFrequencyFor_AfterAddingPreviousSeasonResultBeforeCutoff_Changes()
    {
        // このテストのしかけが、本当の変化を見落とさないことの確認
        var scenario = ForecastScenario.Create();
        var before = Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), scenario.History).ShouldSucceed();

        scenario.AddFinished("2024", new(2024, 3, 23, 5, 0, 0, TimeSpan.Zero), ForecastScenario.Team3, ForecastScenario.Team2, 0, 0);

        Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), scenario.History).ShouldSucceed().ShouldNotBe(before);
    }

    [Fact]
    public void LeagueFrequencyFor_OldestSeason_FailsWithNoPastResults() =>
        Baselines.LeagueFrequencyFor(Make.SeasonOf("2024"), ForecastScenario.Create().History).ShouldFailWith(EvaluationErrors.NoPastResults);

    [Fact]
    public void LeagueFrequencyFor_UnfinishedPreviousSeasonMatches_AreNotUsed()
    {
        // 2024年に結果のない試合だけを足しても変わらない
        var scenario = ForecastScenario.Create();
        scenario.AddScheduled("2024", new(2024, 3, 23, 5, 0, 0, TimeSpan.Zero), ForecastScenario.Team3, ForecastScenario.Team2);

        ShouldBeShares(Baselines.LeagueFrequencyFor(Make.SeasonOf("2025"), scenario.History).ShouldSucceed(), 4, 1, 1);
    }

    [Fact]
    public void LeagueFrequencyFor_SeasonNotInSchedule_Throws() =>
        Should.Throw<ArgumentException>(() => Baselines.LeagueFrequencyFor(Make.SeasonOf("2030"), ForecastScenario.Create().History))
            .ParamName.ShouldBe("season");

    private static void ShouldBeShares(MatchOutcomeProbabilities frequency, int homeWins, int draws, int awayWins)
    {
        double total = homeWins + draws + awayWins;
        frequency.HomeWin.ShouldBe(homeWins / total, 1e-12);
        frequency.Draw.ShouldBe(draws / total, 1e-12);
        frequency.AwayWin.ShouldBe(awayWins / total, 1e-12);
    }
}
