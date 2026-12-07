using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Forecasting;

// 期待値は手計算。例: λ = 1 と 1 なら P(0-0) = e^(−2) ≒ 0.135335、
// 引き分けの確率 = e^(−2) × Σ 1 ÷ (k!)² ≒ 0.135335 × 2.279585 ≒ 0.308508
public class ScoreDistributionTests
{
    [Fact]
    public void Probability_LambdaOneAndOne_ZeroZeroIsEToMinusTwo() =>
        Distribution(1.0, 1.0).Probability(0, 0).ShouldBe(Math.Exp(-2), 1e-6);

    [Fact]
    public void Probability_LambdaOnePointFiveAndOne_OneZeroMatchesPoisson() =>
        Distribution(1.5, 1.0).Probability(1, 0).ShouldBe(0.1231276, 1e-6);

    [Fact]
    public void Probability_LambdaOnePointFiveAndOne_ZeroTwoMatchesPoisson() =>
        // ホームとアウェイが逆だと P(2-0) ≒ 0.092346 になるので、向きも確かめられる
        Distribution(1.5, 1.0).Probability(0, 2).ShouldBe(0.0410425, 1e-6);

    [Fact]
    public void Probability_EveryScore_MatchesAll()
    {
        var distribution = Distribution(1.6, 1.1);

        foreach (var cell in distribution.All)
        {
            distribution.Probability(cell.Score.Home, cell.Score.Away).ShouldBe(cell.Probability);
        }
    }

    [Fact]
    public void All_ProbabilitiesSumToOne() =>
        Distribution(1.7, 0.9).All.Sum(s => s.Probability).ShouldBe(1.0, 1e-12);

    [Fact]
    public void All_Has121ScoresOrderedByHomeThenAway()
    {
        var all = Distribution(1.2, 1.2).All;

        all.Count.ShouldBe(121);
        all[0].Score.ShouldBe(Make.ScoreOf(0, 0));
        all[1].Score.ShouldBe(Make.ScoreOf(0, 1));
        all[11].Score.ShouldBe(Make.ScoreOf(1, 0));
        all[120].Score.ShouldBe(Make.ScoreOf(10, 10));
    }

    [Fact]
    public void Outcomes_LambdaOneAndOne_MatchHandCalculation()
    {
        var outcomes = Distribution(1.0, 1.0).Outcomes;

        outcomes.Draw.ShouldBe(0.308508, 1e-5);
        outcomes.HomeWin.ShouldBe(0.345746, 1e-5);
        outcomes.AwayWin.ShouldBe(0.345746, 1e-5);
    }

    [Fact]
    public void Outcomes_AreSumsOfScoreProbabilities()
    {
        var distribution = Distribution(1.6, 1.1);
        double homeWin = 0, draw = 0, awayWin = 0;
        foreach (var cell in distribution.All)
        {
            if (cell.Score.Home > cell.Score.Away)
            {
                homeWin += cell.Probability;
            }
            else if (cell.Score.Home == cell.Score.Away)
            {
                draw += cell.Probability;
            }
            else
            {
                awayWin += cell.Probability;
            }
        }

        distribution.Outcomes.HomeWin.ShouldBe(homeWin, 1e-12);
        distribution.Outcomes.Draw.ShouldBe(draw, 1e-12);
        distribution.Outcomes.AwayWin.ShouldBe(awayWin, 1e-12);
        (distribution.Outcomes.HomeWin + distribution.Outcomes.Draw + distribution.Outcomes.AwayWin).ShouldBe(1.0, 1e-12);
    }

    [Fact]
    public void Outcomes_SameLambdas_HomeWinEqualsAwayWin()
    {
        var outcomes = Distribution(1.3, 1.3).Outcomes;

        outcomes.HomeWin.ShouldBe(outcomes.AwayWin, 1e-12);
    }

    [Fact]
    public void Outcomes_HigherHomeLambda_HomeWinIsMoreLikely()
    {
        var outcomes = Distribution(2.0, 0.8).Outcomes;

        outcomes.HomeWin.ShouldBeGreaterThan(outcomes.AwayWin);
    }

    [Fact]
    public void MostLikely_TiedProbabilities_OrderedByHomeThenAway()
    {
        // λ = 1 と 1 では、0-0、0-1、1-0、1-1 がすべて e^(−2) で同じ確率
        var top = Distribution(1.0, 1.0).MostLikely(4);

        top.Select(s => s.Score).ShouldBe([Make.ScoreOf(0, 0), Make.ScoreOf(0, 1), Make.ScoreOf(1, 0), Make.ScoreOf(1, 1)]);
    }

    [Fact]
    public void MostLikely_LambdaFiveAndFive_TiedScoresOrderedByHomeThenAway()
    {
        // λ = 5 のポアソン分布は P(4) = P(5)（5^4 ÷ 4! = 5^5 ÷ 5!）なので、4-4、4-5、5-4、5-5 が同じ確率で、いちばん高い。
        // 計算の途中の丸めで同じ確率が崩れると、予想スコア（いちばん確率の高いスコア）が変わってしまう
        var top = Distribution(5.0, 5.0).MostLikely(4);

        top.Select(s => s.Score).ShouldBe([Make.ScoreOf(4, 4), Make.ScoreOf(4, 5), Make.ScoreOf(5, 4), Make.ScoreOf(5, 5)]);
    }

    [Fact]
    public void MostLikely_ReturnsHighestFirst()
    {
        var top = Distribution(2.2, 0.6).MostLikely(3);

        top.Count.ShouldBe(3);
        top[0].Probability.ShouldBeGreaterThanOrEqualTo(top[1].Probability);
        top[1].Probability.ShouldBeGreaterThanOrEqualTo(top[2].Probability);
        top[0].Probability.ShouldBe(Distribution(2.2, 0.6).All.Max(s => s.Probability));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(122)]
    public void MostLikely_CountOutOfRange_Throws(int count) =>
        Should.Throw<ArgumentOutOfRangeException>(() => Distribution(1.0, 1.0).MostLikely(count)).ParamName.ShouldBe("count");

    [Theory]
    [InlineData(-1, 0, "homeGoals")]
    [InlineData(11, 0, "homeGoals")]
    [InlineData(0, -1, "awayGoals")]
    [InlineData(0, 11, "awayGoals")]
    public void Probability_GoalsOutOfRange_Throws(int homeGoals, int awayGoals, string paramName) =>
        Should.Throw<ArgumentOutOfRangeException>(() => Distribution(1.0, 1.0).Probability(homeGoals, awayGoals)).ParamName.ShouldBe(paramName);

    [Fact]
    public void Restore_CellsOfAll_ReproducesProbabilitiesOutcomesAndMostLikely()
    {
        // λ が左右で違う分布（ホームとアウェイを取り違えると、確率と勝ち負けの向きが変わる）
        var original = Distribution(1.7, 0.8);

        var restored = ScoreDistribution.Restore(CellsOf(original)).ShouldSucceed();

        restored.All.ShouldBe(original.All);
        restored.Outcomes.ShouldBe(original.Outcomes);
        restored.MostLikely(5).ShouldBe(original.MostLikely(5));
        restored.Probability(2, 0).ShouldBe(original.Probability(2, 0));
    }

    [Fact]
    public void Restore_ChangingTheCellsAfterwards_DoesNotChangeTheDistribution()
    {
        var cells = CellsOf(Distribution(1.7, 0.8));
        var restored = ScoreDistribution.Restore(cells).ShouldSucceed();
        var before = restored.Probability(0, 0);

        cells[0] = 0.5;

        restored.Probability(0, 0).ShouldBe(before);
    }

    [Theory]
    [InlineData(120)]
    [InlineData(122)]
    public void Restore_WrongNumberOfCells_Fails(int count)
    {
        // どの確率も 0〜1 で、合計も 1。数だけが違う
        var cells = new double[count];
        cells[0] = 1.0;

        ScoreDistribution.Restore(cells).ShouldFailWith(ForecastErrors.InvalidProbabilities);
    }

    [Theory]
    [InlineData(-1e-300)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    public void Restore_NegativeOrNotANumberCell_Fails(double value)
    {
        // 10-10 の確率（約 1e-13）を置き換えるので、-1e-300 では合計は 1 のまま（計算の誤差の幅の中）
        var cells = CellsOf(Distribution(1.7, 0.8));
        cells[120] = value;

        ScoreDistribution.Restore(cells).ShouldFailWith(ForecastErrors.InvalidProbabilities);
    }

    [Fact]
    public void Restore_CellAboveOne_Fails()
    {
        // 1 の次の double。合計のずれ（約 2e-16）は計算の誤差の幅の中なので、確率の範囲だけで断る（1つの確率の上限と、足し合わせた
        // 引き分けの確率の上限の両方で断る。1つの確率の上限だけを外す書き換えは、結果が変わらないので、テストでは見つからない）
        var cells = new double[121];
        cells[0] = 1.0000000000000002;

        ScoreDistribution.Restore(cells).ShouldFailWith(ForecastErrors.InvalidProbabilities);
    }

    [Fact]
    public void Restore_CellsOfZeroAndOne_Succeeds()
    {
        // 0 も 1 も確率。λ が小さいと、ほとんどのスコアの確率は 0 になる
        var cells = new double[121];
        cells[0] = 1.0;

        var restored = ScoreDistribution.Restore(cells).ShouldSucceed();

        restored.Outcomes.Draw.ShouldBe(1.0);
        restored.MostLikely(1)[0].Score.ShouldBe(Make.ScoreOf(0, 0));
    }

    // 合計がちょうど 1 ± 1e-9 になる確率は作れない（1 の近くの double の間隔は約 2.2e-16 で、1e-9 はその倍数でない）ので、
    // 幅の少し内と少し外で確かめる
    [Theory]
    [InlineData(0.9e-9)]
    [InlineData(-0.9e-9)]
    public void Restore_SumWithinTolerance_Succeeds(double offset) =>
        ScoreDistribution.Restore(HalvesWithOffset(offset)).ShouldSucceed();

    [Theory]
    [InlineData(1.1e-9)]
    [InlineData(-1.1e-9)]
    public void Restore_SumBeyondTolerance_Fails(double offset) =>
        ScoreDistribution.Restore(HalvesWithOffset(offset)).ShouldFailWith(ForecastErrors.InvalidProbabilities);

    [Fact]
    public void Restore_CellsValidButOutcomeAboveOne_Fails()
    {
        // 1-0 と 2-0 が半分ずつで、合計は 1 + 0.9e-9（幅の中）。どの確率も 0〜1 だが、足し合わせたホームの勝ちが 1 を超える
        var cells = new double[121];
        cells[11] = 0.5 + 0.9e-9;
        cells[22] = 0.5;

        ScoreDistribution.Restore(cells).ShouldFailWith(ForecastErrors.InvalidProbabilities);
    }

    // 読み戻しの決まりで、アプリが作った分布を断らない。期待得点の両端（とても小さいと 0-0 の確率が 1 になり、引き分けが 1 ちょうどになる。
    // 1 の近くの double の間隔（約 1.1e-16 と 2.2e-16）の前後では、割り戻しと足し合わせの丸めが変わる）
    [Theory]
    [InlineData(double.Epsilon, double.Epsilon)]
    [InlineData(1e-17, 1e-17)]
    [InlineData(1.1e-16, 2.2e-16)]
    [InlineData(2.2e-16, 1.1e-16)]
    [InlineData(1e-9, 1e-9)]
    [InlineData(5.0, double.Epsilon)]
    [InlineData(double.Epsilon, 5.0)]
    [InlineData(5.0, 5.0)]
    public void Restore_CellsFromExpectedGoalsAtTheEdges_Succeeds(double home, double away)
    {
        var original = Distribution(home, away);

        var restored = ScoreDistribution.Restore(CellsOf(original)).ShouldSucceed();

        restored.Outcomes.ShouldBe(original.Outcomes);
    }

    [Fact]
    public void Restore_CellsFromRandomExpectedGoals_Succeeds()
    {
        // 期待得点の範囲（0 より大きく 5 以下）の全体と、とても小さい値（1e-18〜1e-14）を、決まった種の乱数で流す
        var random = new Random(20261207);
        for (var i = 0; i < 20_000; i++)
        {
            var (home, away) = i % 4 == 0
                ? (Math.Pow(10, -18 + (4 * random.NextDouble())), Math.Pow(10, -18 + (4 * random.NextDouble())))
                : (5.0 * (1.0 - random.NextDouble()), 5.0 * (1.0 - random.NextDouble()));
            var original = Distribution(home, away);

            var restored = ScoreDistribution.Restore(CellsOf(original));

            restored.IsSuccess.ShouldBeTrue($"home = {home:R}, away = {away:R}");
        }
    }

    private static ScoreDistribution Distribution(double home, double away) =>
        ScoreDistribution.FromExpectedGoals(ExpectedGoals.Create(home, away).ShouldSucceed());

    private static double[] CellsOf(ScoreDistribution distribution) => [.. distribution.All.Select(s => s.Probability)];

    // 0-0 と 0-1 が半分ずつで、合計が 1 + offset
    private static double[] HalvesWithOffset(double offset)
    {
        var cells = new double[121];
        cells[0] = 0.5 + offset;
        cells[1] = 0.5;
        return cells;
    }
}
