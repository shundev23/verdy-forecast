using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Reviews;

public class MatchStatsTests
{
    [Fact]
    public void Create_KeepsBothTeams()
    {
        var verdy = PossessionOf(55);
        var opponent = PossessionOf(45);

        var stats = MatchStats.Create(verdy, opponent).ShouldSucceed();

        stats.Verdy.ShouldBe(verdy);
        stats.Opponent.ShouldBe(opponent);
    }

    [Theory]
    [InlineData(54)]
    [InlineData(56)]
    public void Create_PossessionNotTotal100_Fails(int verdyPossession) =>
        MatchStats.Create(PossessionOf(verdyPossession), PossessionOf(45)).ShouldFailWith(ReviewErrors.PossessionNotTotal);

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    public void Create_PossessionTotal100AtBoundary_Succeeds(int verdyPossession, int opponentPossession) =>
        MatchStats.Create(PossessionOf(verdyPossession), PossessionOf(opponentPossession)).ShouldSucceed();

    [Fact]
    public void Create_OnlyVerdyPossession_Succeeds() =>
        MatchStats.Create(PossessionOf(55), TeamMatchStats.Empty).ShouldSucceed();

    [Fact]
    public void Create_OnlyOpponentPossession_Succeeds() =>
        MatchStats.Create(TeamMatchStats.Empty, PossessionOf(45)).ShouldSucceed();

    [Fact]
    public void IsEmpty_BothTeamsEmpty_IsTrue() =>
        MatchStats.Create(TeamMatchStats.Empty, TeamMatchStats.Empty).ShouldSucceed().IsEmpty.ShouldBeTrue();

    [Fact]
    public void IsEmpty_OnlyVerdyHasValue_IsFalse() =>
        MatchStats.Create(PossessionOf(55), TeamMatchStats.Empty).ShouldSucceed().IsEmpty.ShouldBeFalse();

    [Fact]
    public void IsEmpty_OnlyOpponentHasValue_IsFalse() =>
        MatchStats.Create(TeamMatchStats.Empty, PossessionOf(45)).ShouldSucceed().IsEmpty.ShouldBeFalse();

    [Fact]
    public void Create_SameValues_AreEqual() =>
        MatchStats.Create(PossessionOf(55), PossessionOf(45)).ShouldSucceed()
            .ShouldBe(MatchStats.Create(PossessionOf(55), PossessionOf(45)).ShouldSucceed());

    private static TeamMatchStats PossessionOf(int possession) =>
        TeamMatchStats.Create(possession, null, null, null, null, null).ShouldSucceed();
}
