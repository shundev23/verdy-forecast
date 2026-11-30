using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Matches;

public class MatchTests
{
    private static readonly TeamId _home = new(1);
    private static readonly TeamId _away = new(2);

    [Fact]
    public void Schedule_DifferentTeams_IsScheduledWithoutScore()
    {
        var match = Match.Schedule(Make.SeasonOf("2026-27"), Make.KickoffAt(28, 5), _home, _away).ShouldSucceed();

        match.Season.ShouldBe(Make.SeasonOf("2026-27"));
        match.Kickoff.ShouldBe(Make.KickoffAt(28, 5));
        match.HomeTeamId.ShouldBe(_home);
        match.AwayTeamId.ShouldBe(_away);
        match.Status.ShouldBe(MatchStatus.Scheduled);
        match.Score.ShouldBeNull();
        match.WasSuspended.ShouldBeFalse();
    }

    [Fact]
    public void Schedule_SameTeams_Fails() =>
        Match.Schedule(Make.SeasonOf(), Make.KickoffAt(), _home, _home).ShouldFailWith(MatchErrors.SameTeams);

    [Fact]
    public void SideOf_ReturnsSideOrNull()
    {
        var match = Make.ScheduledMatch(_home, _away);

        match.SideOf(_home).ShouldBe(Side.Home);
        match.SideOf(_away).ShouldBe(Side.Away);
        match.SideOf(new TeamId(3)).ShouldBeNull();
    }

    [Fact]
    public void RecordResult_Scheduled_FinishesWithScore()
    {
        var match = Make.ScheduledMatch(_home, _away);

        match.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        match.Status.ShouldBe(MatchStatus.Finished);
        match.Score.ShouldBe(Make.ScoreOf(2, 1));
    }

    [Fact]
    public void RecordResult_Finished_ReplacesScore()
    {
        var match = Make.ScheduledMatch(_home, _away);
        match.RecordResult(Make.ScoreOf(2, 1)).ShouldSucceed();

        match.RecordResult(Make.ScoreOf(2, 2)).ShouldSucceed();

        match.Status.ShouldBe(MatchStatus.Finished);
        match.Score.ShouldBe(Make.ScoreOf(2, 2));
    }

    [Fact]
    public void RecordResult_Postponed_FailsAndKeepsState()
    {
        var match = Make.ScheduledMatch(_home, _away);
        match.Postpone().ShouldSucceed();

        match.RecordResult(Make.ScoreOf(2, 1)).ShouldFailWith(MatchErrors.Postponed);

        match.Status.ShouldBe(MatchStatus.Postponed);
        match.Score.ShouldBeNull();
    }

    [Fact]
    public void Postpone_Scheduled_BecomesPostponed()
    {
        var match = Make.ScheduledMatch(_home, _away);

        match.Postpone().ShouldSucceed();

        match.Status.ShouldBe(MatchStatus.Postponed);
        match.WasSuspended.ShouldBeFalse();
    }

    [Fact]
    public void Suspend_Scheduled_BecomesPostponedAndSuspended()
    {
        var match = Make.ScheduledMatch(_home, _away);

        match.Suspend().ShouldSucceed();

        match.Status.ShouldBe(MatchStatus.Postponed);
        match.WasSuspended.ShouldBeTrue();
    }

    [Fact]
    public void Suspend_Postponed_BecomesSuspended()
    {
        var match = Make.ScheduledMatch(_home, _away);
        match.Postpone().ShouldSucceed();

        match.Suspend().ShouldSucceed();

        match.Status.ShouldBe(MatchStatus.Postponed);
        match.WasSuspended.ShouldBeTrue();
    }

    [Fact]
    public void Suspend_Finished_FailsAndKeepsState()
    {
        var match = Make.ScheduledMatch(_home, _away);
        match.RecordResult(Make.ScoreOf(0, 0)).ShouldSucceed();

        match.Suspend().ShouldFailWith(MatchErrors.AlreadyFinished);

        match.Status.ShouldBe(MatchStatus.Finished);
        match.WasSuspended.ShouldBeFalse();
    }

    [Fact]
    public void Reschedule_Suspended_IsScheduledButStaysSuspended()
    {
        // 中断の印は、日時を決め直しても、延期にし直しても、結果を記録しても外れない
        var match = Make.ScheduledMatch(_home, _away);
        match.Suspend().ShouldSucceed();

        match.Reschedule(Make.KickoffAt(day: 30, hour: 10)).ShouldSucceed();
        match.Status.ShouldBe(MatchStatus.Scheduled);
        match.WasSuspended.ShouldBeTrue();

        match.Postpone().ShouldSucceed();
        match.WasSuspended.ShouldBeTrue();

        match.Reschedule(Make.KickoffAt(day: 30, hour: 10)).ShouldSucceed();
        match.RecordResult(Make.ScoreOf(1, 1)).ShouldSucceed();
        match.WasSuspended.ShouldBeTrue();
    }

    [Fact]
    public void Postpone_Finished_FailsAndKeepsState()
    {
        var match = Make.ScheduledMatch(_home, _away);
        match.RecordResult(Make.ScoreOf(0, 0)).ShouldSucceed();

        match.Postpone().ShouldFailWith(MatchErrors.AlreadyFinished);

        match.Status.ShouldBe(MatchStatus.Finished);
    }

    [Fact]
    public void Reschedule_Postponed_SetsKickoffAndBecomesScheduled()
    {
        var match = Make.ScheduledMatch(_home, _away);
        match.Postpone().ShouldSucceed();

        match.Reschedule(Make.KickoffAt(day: 30, hour: 10)).ShouldSucceed();

        match.Kickoff.ShouldBe(Make.KickoffAt(day: 30, hour: 10));
        match.Status.ShouldBe(MatchStatus.Scheduled);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void IsOpenForPredictions_AroundKickoff_ClosesAtKickoff(int secondsFromKickoff, bool expected)
    {
        var match = Make.ScheduledMatch(_home, _away);

        match.IsOpenForPredictions(new FakeTimeProvider(match.Kickoff.Utc.AddSeconds(secondsFromKickoff))).ShouldBe(expected);
    }

    [Fact]
    public void IsOpenForPredictions_Postponed_IsClosedEvenBeforeKickoff()
    {
        var match = Make.ScheduledMatch(_home, _away);
        match.Postpone().ShouldSucceed();

        match.IsOpenForPredictions(new FakeTimeProvider(match.Kickoff.Utc.AddDays(-1))).ShouldBeFalse();
    }

    [Fact]
    public void IsOpenForPredictions_Finished_IsClosedEvenBeforeKickoff()
    {
        var match = Make.ScheduledMatch(_home, _away);
        match.RecordResult(Make.ScoreOf(1, 0)).ShouldSucceed();

        match.IsOpenForPredictions(new FakeTimeProvider(match.Kickoff.Utc.AddDays(-1))).ShouldBeFalse();
    }

    [Fact]
    public void IsOpenForPredictions_RescheduledToLater_IsOpenUntilNewKickoff()
    {
        var match = Make.ScheduledMatch(_home, _away);
        var afterOriginalKickoff = match.Kickoff.Utc.AddHours(1);
        match.Postpone().ShouldSucceed();
        match.Reschedule(Make.KickoffAt(day: 30, hour: 10)).ShouldSucceed();

        match.IsOpenForPredictions(new FakeTimeProvider(afterOriginalKickoff)).ShouldBeTrue();
        match.IsOpenForPredictions(new FakeTimeProvider(match.Kickoff.Utc)).ShouldBeFalse();
    }

    [Fact]
    public void IsOpenForPredictions_SuspendedThenRescheduled_StaysClosedBeforeNewKickoff()
    {
        // 始まってから中断した試合は、日時を決め直しても、新しいキックオフの前に予想を変えられない（3-2c）
        var match = Make.ScheduledMatch(_home, _away);
        var afterOriginalKickoff = match.Kickoff.Utc.AddHours(1);
        match.Suspend().ShouldSucceed();
        match.Reschedule(Make.KickoffAt(day: 30, hour: 10)).ShouldSucceed();

        match.IsOpenForPredictions(new FakeTimeProvider(afterOriginalKickoff)).ShouldBeFalse();
        match.IsOpenForPredictions(new FakeTimeProvider(match.Kickoff.Utc.AddSeconds(-1))).ShouldBeFalse();
    }

    [Fact]
    public void Reschedule_Finished_FailsAndKeepsKickoff()
    {
        var match = Make.ScheduledMatch(_home, _away);
        var originalKickoff = match.Kickoff;
        match.RecordResult(Make.ScoreOf(1, 0)).ShouldSucceed();

        match.Reschedule(Make.KickoffAt(day: 30, hour: 10)).ShouldFailWith(MatchErrors.AlreadyFinished);

        match.Kickoff.ShouldBe(originalKickoff);
        match.Status.ShouldBe(MatchStatus.Finished);
    }
}
