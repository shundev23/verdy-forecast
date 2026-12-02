using System.Globalization;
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
    public void Create_NegativeShots_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, -1, null, null, null, null).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public void Create_NegativeShotsOnTarget_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, null, -1, null, null, null).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public void Create_NegativeCornerKicks_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, null, null, -1, null, null).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public void Create_NegativeDistance_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, null, null, null, -0.001m, null).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public void Create_NegativeSprints_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, null, null, null, null, -1).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    // ---- 上限（入れ間違いを止めるための値。作業指示書 3-3） ----

    [Fact]
    public void Create_ValuesAtUpperLimits_Succeeds() =>
        TeamMatchStats.Create(null, 99, 99, 99, 200m, 999).ShouldSucceed();

    [Fact]
    public void Create_ShotsOverLimit_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, 100, null, null, null, null).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public void Create_ShotsOnTargetOverLimitWithoutShots_FailsWithOutOfRange() =>
        // シュートの数を入れていないと「シュートの数以下」の決まりで止まらないので、枠内シュートにも上限が要る
        TeamMatchStats.Create(null, null, 100, null, null, null).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public void Create_CornerKicksOverLimit_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, null, null, 100, null, null).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public void Create_DistanceOverLimit_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, null, null, null, 200.001m, null).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public void Create_SprintsOverLimit_FailsWithOutOfRange() =>
        TeamMatchStats.Create(null, null, null, null, null, 1000).ShouldFailWith(ReviewErrors.StatsValueOutOfRange);

    // ---- 走行距離の刻み（小数第3位まで。値で確かめる） ----

    [Theory]
    [InlineData("115.123")]
    [InlineData("0.001")]
    [InlineData("115.2000")] // 小数の桁数だけが多い値も通す
    public void Create_DistanceOnStep_Succeeds(string distance) =>
        TeamMatchStats.Create(null, null, null, null, decimal.Parse(distance, CultureInfo.InvariantCulture), null).ShouldSucceed();

    [Theory]
    [InlineData("115.1235")]
    [InlineData("0.0005")]
    public void Create_DistanceOffStep_FailsWithInvalidStep(string distance) =>
        TeamMatchStats.Create(null, null, null, null, decimal.Parse(distance, CultureInfo.InvariantCulture), null)
            .ShouldFailWith(ReviewErrors.DistanceInvalidStep);

    [Fact]
    public void Create_DistanceWithTrailingZeros_EqualsSameValue()
    {
        // 小数の桁数が違っても同じ値なら同じスタッツ（DB の decimal の列で桁がそろっても、保存し直したときに「変わった」にならない）
        TeamMatchStats.Create(null, null, null, null, 115.2000m, null).ShouldSucceed()
            .ShouldBe(TeamMatchStats.Create(null, null, null, null, 115.2m, null).ShouldSucceed());
    }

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
