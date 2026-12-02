using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Matches;

public class TeamScoreTests
{
    [Fact]
    public void Create_ZeroZero_Succeeds()
    {
        var score = TeamScore.Create(0, 0).ShouldSucceed();

        score.GoalsFor.ShouldBe(0);
        score.GoalsAgainst.ShouldBe(0);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void Create_NegativeGoals_Fails(int goalsFor, int goalsAgainst) =>
        TeamScore.Create(goalsFor, goalsAgainst).ShouldFailWith(MatchErrors.NegativeGoals);

    [Theory]
    [InlineData(2, 1, TeamOutcome.Win)]
    [InlineData(1, 1, TeamOutcome.Draw)]
    [InlineData(0, 0, TeamOutcome.Draw)]
    [InlineData(0, 1, TeamOutcome.Loss)]
    public void Outcome_FollowsGoals(int goalsFor, int goalsAgainst, TeamOutcome expected) =>
        Make.TeamScoreOf(goalsFor, goalsAgainst).Outcome.ShouldBe(expected);
}
