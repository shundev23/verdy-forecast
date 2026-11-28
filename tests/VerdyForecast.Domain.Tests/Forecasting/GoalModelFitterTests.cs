using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Forecasting;

public class GoalModelFitterTests
{
    private const int Seed = 20261126;
    private static readonly DateTimeOffset _firstKickoff = new(2024, 2, 1, 5, 0, 0, TimeSpan.Zero);

    // 元の係数: ホームの平均 1.5点、アウェイの平均 1.1点、Elo 100点の差で期待得点が e^0.15 ≒ 1.16 倍
    private static readonly GoalModelCoefficients _truth =
        GoalModelCoefficients.Create(Math.Log(1.5), Math.Log(1.1), 0.15).Value;

    [Fact]
    public void Fit_SyntheticData_RecoversOriginalCoefficients()
    {
        var observations = SyntheticMatches.Generate(_truth, count: 2000, Seed, _firstKickoff);

        var fitted = GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldSucceed();

        // 2,000試合での推定のぶれ（標準誤差）は 0.02 程度なので、その2倍以上の幅で確かめる
        fitted.HomeIntercept.ShouldBe(_truth.HomeIntercept, 0.05);
        fitted.AwayIntercept.ShouldBe(_truth.AwayIntercept, 0.05);
        fitted.Slope.ShouldBe(_truth.Slope, 0.05);
    }

    [Fact]
    public void Fit_AtOptimum_LikelihoodEquationsHold()
    {
        // 最尤推定では、対数尤度を3つの係数それぞれで微分した値が0になる。切片の2つは「予測した得点の合計 = 実際の得点の合計」、
        // 傾きは「Δ を掛けた（実際の得点 − 期待得点）の合計 = 0」（ホームは足し、アウェイは引く）。
        // 切片の2つは傾きが0のままでも成り立つので、傾きの式も確かめる
        var observations = SyntheticMatches.Generate(_truth, count: 500, Seed, _firstKickoff);

        var fitted = GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldSucceed();

        var expected = observations.Select(o => fitted.ExpectedGoalsFor(o.HomeRatingBefore, o.AwayRatingBefore).Value).ToList();
        expected.Sum(e => e.Home).ShouldBe(observations.Sum(o => o.Score.Home), 1e-6);
        expected.Sum(e => e.Away).ShouldBe(observations.Sum(o => o.Score.Away), 1e-6);
        observations.Zip(expected, (o, e) => o.RatingDifference * (o.Score.Home - e.Home - (o.Score.Away - e.Away))).Sum().ShouldBe(0, 1e-5);
    }

    [Fact]
    public void Fit_RatingDifferencesCancelOut_ReturnsExactFit()
    {
        // Δ = +1 で 2-1 が15試合、Δ = −1 で 1-2 が15試合。すべての試合の得点とぴったり合う係数があり、
        // e^(a + b) = 2、e^(a − b) = 1 から、a(ホーム) = a(アウェイ) = b = ln(2) ÷ 2。
        // Δ の合計が0なので、最初の一歩では切片がちょうど0だけ動く。収束の判定が、傾きがまだ動いていることを見落とさないかの確認
        var observations = BalancedObservations();

        var fitted = GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldSucceed();

        fitted.HomeIntercept.ShouldBe(Math.Log(2) / 2, 1e-8);
        fitted.AwayIntercept.ShouldBe(Math.Log(2) / 2, 1e-8);
        fitted.Slope.ShouldBe(Math.Log(2) / 2, 1e-8);
    }

    [Fact]
    public void Fit_IterationLimitReached_FailsWithNotConverged()
    {
        // 上の「Δ の合計が0」のデータは、5回目の一歩で収束する（一歩の大きさは約 0.33、0.057、0.0018、0.0000019、3e-12）。
        // 反復の上限を4回にすると、収束する前に上限に届くので、推定しない
        var observations = BalancedObservations();

        GoalModelFitter.Fit(observations, CutoffAfter(observations), maxIterations: 4).ShouldFailWith(ForecastErrors.NotConverged);
    }

    [Fact]
    public void Fit_FirstNewtonStepOvershoots_HalvesStepAndReachesOptimum()
    {
        // 29試合は Elo が同じで 1-1、1試合だけ Elo の差が 300（Δ = 3）で 8-0。
        // 手計算では、最初のニュートン法の一歩で傾きが約 1.21 になり、対数尤度が約 −59.2 から約 −69.9 に下がる。
        // そのため一歩を半分にする処理を通る（半分なら約 −49.9 に上がるので、それを採る）
        var observations = Enumerable.Range(0, 29)
            .Select(i => Observation(i, 1500, 1500, Make.ScoreOf(1, 1)))
            .Append(Observation(29, 1650, 1350, Make.ScoreOf(8, 0)))
            .ToList();

        var fitted = GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldSucceed();

        // 最尤推定の条件: 予測した得点の合計が、実際の得点の合計（ホーム 37点、アウェイ 29点）と一致する。
        // 8-0 の試合の期待得点は約 8.1 で、ExpectedGoals の上限（5）を超えるので、式から直接計算する
        var predictedHome = observations.Sum(o => Math.Exp(fitted.HomeIntercept + (fitted.Slope * o.RatingDifference)));
        var predictedAway = observations.Sum(o => Math.Exp(fitted.AwayIntercept - (fitted.Slope * o.RatingDifference)));
        predictedHome.ShouldBe(37, 1e-6);
        predictedAway.ShouldBe(29, 1e-6);

        // 手で解いた値: 1-1 の29試合から a(ホーム) = a(アウェイ) = a になり、w = e^(3b) は 29w² − 232w − 37 = 0 の正の解
        // （w ≒ 8.1564、b ≒ 0.6996、a = ln(37 ÷ (29 + w)) ≒ −0.0042）
        var w = (116 + Math.Sqrt(14529)) / 29;
        fitted.Slope.ShouldBe(Math.Log(w) / 3, 1e-6);
        fitted.HomeIntercept.ShouldBe(Math.Log(37 / (29 + w)), 1e-6);
        fitted.AwayIntercept.ShouldBe(Math.Log(37 / (29 + w)), 1e-6);

        // 一歩を半分にすると6回で収束する。半分にしないと、行き過ぎから戻るのに8回かかり、6回では収束しない
        GoalModelFitter.Fit(observations, CutoffAfter(observations), maxIterations: 6).ShouldSucceed();
    }

    [Fact]
    public void Fit_FullFirstStepWouldBreakSolver_HalvesStepAndReachesOptimum()
    {
        // 39試合は Elo が同じ（0-0 が37試合、1-0 と 0-1 が1試合ずつ）、1試合だけ Δ = 3 で 8-0。平均得点が小さいので、
        // 最初のニュートン法の一歩をそのまま進むと傾きが約 10.7（8-0 の試合の期待得点が約 8 兆）になり、そこでは連立方程式が解けない。
        // 一歩を何度か半分にすれば、最尤推定に着く（一歩を半分にする処理が、ないと困る場面の確認）
        var observations = Enumerable.Range(0, 37)
            .Select(i => Observation(i, 1500, 1500, Make.ScoreOf(0, 0)))
            .Append(Observation(37, 1500, 1500, Make.ScoreOf(1, 0)))
            .Append(Observation(38, 1500, 1500, Make.ScoreOf(0, 1)))
            .Append(Observation(39, 1650, 1350, Make.ScoreOf(8, 0)))
            .ToList();

        var fitted = GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldSucceed();

        // 手で解いた値: w = e^(3b) は w² − 312w − 9 = 0 の正の解で、a(ホーム) = a(アウェイ) = −ln(39 + 1/w)
        var w = (312 + Math.Sqrt(97380)) / 2;
        fitted.Slope.ShouldBe(Math.Log(w) / 3, 1e-6);
        fitted.HomeIntercept.ShouldBe(-Math.Log(39 + (1 / w)), 1e-6);
        fitted.AwayIntercept.ShouldBe(-Math.Log(39 + (1 / w)), 1e-6);
    }

    [Fact]
    public void Fit_SameDataTwice_ReturnsSameCoefficients()
    {
        var observations = SyntheticMatches.Generate(_truth, count: 300, Seed, _firstKickoff);

        var first = GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldSucceed();
        var second = GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldSucceed();

        second.ShouldBe(first);
    }

    [Fact]
    public void Fit_LastMatchOneSecondBeforeCutoff_Succeeds()
    {
        var observations = SyntheticMatches.Generate(_truth, count: 300, Seed, _firstKickoff);
        var cutoff = KickoffTime.From(observations[^1].Kickoff.Utc.AddSeconds(1));

        GoalModelFitter.Fit(observations, cutoff).ShouldSucceed();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Fit_MatchAtOrAfterCutoff_FailsWithDataAfterCutoff(int secondsFromLastKickoff)
    {
        var observations = SyntheticMatches.Generate(_truth, count: 300, Seed, _firstKickoff);
        var cutoff = KickoffTime.From(observations[^1].Kickoff.Utc.AddSeconds(secondsFromLastKickoff));

        GoalModelFitter.Fit(observations, cutoff).ShouldFailWith(ForecastErrors.DataAfterCutoff);
    }

    [Fact]
    public void Fit_ThirtyMatches_Succeeds()
    {
        var observations = SyntheticMatches.Generate(_truth, count: GoalModelFitter.MinObservations, Seed, _firstKickoff);

        GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldSucceed();
    }

    [Fact]
    public void Fit_TwentyNineMatches_FailsWithTooFewObservations()
    {
        var observations = SyntheticMatches.Generate(_truth, count: GoalModelFitter.MinObservations - 1, Seed, _firstKickoff);

        GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldFailWith(ForecastErrors.TooFewObservations);
    }

    [Fact]
    public void Fit_NoMatches_FailsWithTooFewObservations() =>
        GoalModelFitter.Fit([], KickoffTime.From(_firstKickoff)).ShouldFailWith(ForecastErrors.TooFewObservations);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fit_OneSideNeverScores_FailsWithNoGoals(bool homeNeverScores)
    {
        var observations = Enumerable.Range(0, 40)
            .Select(i => Observation(i, 1500 + (i * 5), 1500, homeNeverScores ? Make.ScoreOf(0, i % 3) : Make.ScoreOf(i % 3, 0)))
            .ToList();

        GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldFailWith(ForecastErrors.NoGoals);
    }

    [Fact]
    public void Fit_AllRatingDifferencesSame_FailsWithNotEstimable()
    {
        var observations = Enumerable.Range(0, 40)
            .Select(i => Observation(i, 1550, 1500, Make.ScoreOf(i % 3, (i + 1) % 2)))
            .ToList();

        GoalModelFitter.Fit(observations, CutoffAfter(observations)).ShouldFailWith(ForecastErrors.NotEstimable);
    }

    [Fact]
    public void GoalObservation_RatingDifference_IsHundredthOfDifference() =>
        Observation(0, 1650, 1500, Make.ScoreOf(1, 0)).RatingDifference.ShouldBe(1.5, 1e-12);

    [Theory]
    [InlineData(double.NaN, 1500)]
    [InlineData(1500, double.NegativeInfinity)]
    public void GoalObservation_NonFiniteRating_Fails(double homeRating, double awayRating) =>
        GoalObservation.Create(KickoffTime.From(_firstKickoff), homeRating, awayRating, Make.ScoreOf(1, 0))
            .ShouldFailWith(ForecastErrors.InvalidRating);

    [Fact]
    public void GoalObservation_RatingDifferenceOverflows_Fails() =>
        // それぞれは有限でも、差（1e308 − (−1e308)）は無限大になる
        GoalObservation.Create(KickoffTime.From(_firstKickoff), 1e308, -1e308, Make.ScoreOf(1, 0))
            .ShouldFailWith(ForecastErrors.InvalidRating);

    // Δ = +1（1550 対 1450）で 2-1 が15試合、Δ = −1（1450 対 1550）で 1-2 が15試合
    private static List<GoalObservation> BalancedObservations() =>
        Enumerable.Range(0, 30)
            .Select(i => i < 15 ? Observation(i, 1550, 1450, Make.ScoreOf(2, 1)) : Observation(i, 1450, 1550, Make.ScoreOf(1, 2)))
            .ToList();

    private static GoalObservation Observation(int index, double homeRating, double awayRating, Score score) =>
        GoalObservation.Create(KickoffTime.From(_firstKickoff.AddHours(index)), homeRating, awayRating, score).ShouldSucceed();

    private static KickoffTime CutoffAfter(IReadOnlyList<GoalObservation> observations) =>
        KickoffTime.From(observations[^1].Kickoff.Utc.AddDays(1));
}
