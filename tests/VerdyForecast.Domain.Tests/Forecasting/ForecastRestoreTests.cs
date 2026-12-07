using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Forecasting;

/// <summary>
/// 保存した予想の読み戻し（作業指示書の「4-1c で決めたこと」）。値はどれも別々にして、取り違えたら分かるようにする。
/// </summary>
public class ForecastRestoreTests
{
    private static readonly MatchId _matchId = new(7);

    // 作った日時と材料の時点は、100ナノ秒の単位まで違う値にする
    private static readonly DateTimeOffset _createdAt = new DateTimeOffset(2026, 11, 28, 3, 0, 0, TimeSpan.Zero).AddTicks(1_234_567);
    private static readonly DateTimeOffset _dataAsOf = new DateTimeOffset(2026, 11, 28, 2, 0, 0, TimeSpan.Zero).AddTicks(7_654_321);

    [Fact]
    public void Restore_KeepsEveryValue()
    {
        var expectedGoals = ExpectedGoals.Create(1.7, 0.8).ShouldSucceed();
        var distribution = ScoreDistribution.FromExpectedGoals(expectedGoals);

        var forecast = Forecast.Restore(
            _matchId,
            Make.NameOf("2026-08-01-v1"),
            _createdAt,
            _dataAsOf,
            1523.5,
            1488.25,
            expectedGoals,
            distribution,
            Make.SeasonOf("2025")).ShouldSucceed();

        forecast.MatchId.ShouldBe(_matchId);
        forecast.ModelVersionName.ShouldBe(Make.NameOf("2026-08-01-v1"));
        forecast.CreatedAt.ShouldBe(_createdAt);
        forecast.DataAsOf.ShouldBe(_dataAsOf);
        forecast.HomeRatingBefore.ShouldBe(1523.5);
        forecast.AwayRatingBefore.ShouldBe(1488.25);
        forecast.ExpectedGoals.ShouldBe(expectedGoals);
        forecast.Distribution.ShouldBeSameAs(distribution);
        forecast.Outcomes.ShouldBe(distribution.Outcomes);
        forecast.MostLikelyScore.ShouldBe(distribution.MostLikely(1)[0].Score);
        forecast.EloStartSeason.ShouldBe(Make.SeasonOf("2025"));
    }

    [Theory]
    [InlineData(double.NaN, 1500.0)]
    [InlineData(1500.0, double.NaN)]
    [InlineData(double.PositiveInfinity, 1500.0)]
    [InlineData(1500.0, double.NegativeInfinity)]
    [InlineData(double.PositiveInfinity, double.PositiveInfinity)]
    [InlineData(1e308, -1e308)]
    public void Restore_RatingsNotFiniteOrDifferenceOverflows_FailsWithInvalidRating(double home, double away) =>
        Restore(home, away).ShouldFailWith(ForecastErrors.InvalidRating);

    [Fact]
    public void Restore_LargeRatingsWithFiniteDifference_Succeeds() =>
        // Elo の値の範囲は決めていない。差が有限なら読み戻せる
        Restore(1e308, 0).ShouldSucceed();

    private static Result<Forecast> Restore(double homeRatingBefore, double awayRatingBefore)
    {
        var expectedGoals = ExpectedGoals.Create(1.7, 0.8).ShouldSucceed();
        return Forecast.Restore(
            _matchId,
            Make.NameOf("2026-08-01-v1"),
            _createdAt,
            _dataAsOf,
            homeRatingBefore,
            awayRatingBefore,
            expectedGoals,
            ScoreDistribution.FromExpectedGoals(expectedGoals),
            Make.SeasonOf("2025"));
    }
}
