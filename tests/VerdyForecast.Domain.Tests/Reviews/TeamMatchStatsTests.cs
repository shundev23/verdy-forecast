using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Reviews;

public class TeamMatchStatsTests
{
    [Fact]
    public void Create_AllValues_KeepsThem()
    {
        var stats = TeamMatchStats.Create(55, 12, 5, 6, 115.2m, 150).ShouldSucceed();

        stats.PossessionPercent.ShouldBe(55);
        stats.Shots.ShouldBe(12);
        stats.ShotsOnTarget.ShouldBe(5);
        stats.CornerKicks.ShouldBe(6);
        stats.DistanceKm.ShouldBe(115.2m);
        stats.Sprints.ShouldBe(150);
    }

    [Fact]
    public void Create_AllNull_EqualsEmpty() =>
        TeamMatchStats.Create(null, null, null, null, null, null).ShouldSucceed().ShouldBe(TeamMatchStats.Empty);

    [Fact]
    public void Empty_HasNoValues()
    {
        var stats = TeamMatchStats.Empty;

        stats.PossessionPercent.ShouldBeNull();
        stats.Shots.ShouldBeNull();
        stats.ShotsOnTarget.ShouldBeNull();
        stats.CornerKicks.ShouldBeNull();
        stats.DistanceKm.ShouldBeNull();
        stats.Sprints.ShouldBeNull();
    }

    [Fact]
    public void Create_AllZero_Succeeds() => TeamMatchStats.Create(0, 0, 0, 0, 0m, 0).ShouldSucceed();

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Create_PossessionAtBoundary_Succeeds(int possession) =>
        TeamMatchStats.Create(possession, null, null, null, null, null).ShouldSucceed().PossessionPercent.ShouldBe(possession);

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Create_PossessionOutOfRange_Fails(int possession) =>
        TeamMatchStats.Create(possession, null, null, null, null, null).ShouldFailWith(ReviewErrors.PossessionOutOfRange);

    [Fact]
    public void Create_NegativeShots_FailsWithNegativeValue() =>
        TeamMatchStats.Create(null, -1, null, null, null, null).ShouldFailWith(ReviewErrors.NegativeStatsValue);

    [Fact]
    public void Create_NegativeShotsOnTarget_FailsWithNegativeValue() =>
        TeamMatchStats.Create(null, null, -1, null, null, null).ShouldFailWith(ReviewErrors.NegativeStatsValue);

    [Fact]
    public void Create_NegativeCornerKicks_FailsWithNegativeValue() =>
        TeamMatchStats.Create(null, null, null, -1, null, null).ShouldFailWith(ReviewErrors.NegativeStatsValue);

    [Fact]
    public void Create_NegativeDistance_FailsWithNegativeValue() =>
        TeamMatchStats.Create(null, null, null, null, -0.1m, null).ShouldFailWith(ReviewErrors.NegativeStatsValue);

    [Fact]
    public void Create_NegativeSprints_FailsWithNegativeValue() =>
        TeamMatchStats.Create(null, null, null, null, null, -1).ShouldFailWith(ReviewErrors.NegativeStatsValue);

    [Fact]
    public void Create_ShotsOnTargetEqualToShots_Succeeds() =>
        TeamMatchStats.Create(null, 5, 5, null, null, null).ShouldSucceed();

    [Fact]
    public void Create_ShotsOnTargetOverShots_Fails() =>
        TeamMatchStats.Create(null, 5, 6, null, null, null).ShouldFailWith(ReviewErrors.ShotsOnTargetExceedShots);

    [Fact]
    public void Create_ShotsOnTargetWithoutShots_Succeeds() =>
        TeamMatchStats.Create(null, null, 3, null, null, null).ShouldSucceed();

    [Fact]
    public void Create_PossessionOutOfRangeAndNegativeShots_ReportsPossessionFirst() =>
        TeamMatchStats.Create(-1, -1, null, null, null, null).ShouldFailWith(ReviewErrors.PossessionOutOfRange);
}
