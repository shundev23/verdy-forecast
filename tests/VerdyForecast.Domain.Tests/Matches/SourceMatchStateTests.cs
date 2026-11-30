using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Matches;

/// <summary>取得元から受け取った試合1つの、状態、キックオフ、スコアの確かめ方（作業指示書 3-2c）。</summary>
public class SourceMatchStateTests
{
    private static readonly KickoffTime _kickoff = Make.KickoffAt(28, 5);

    // キックオフの3時間後（終わった試合を取り込む、ふつうの時刻）
    private static readonly DateTimeOffset _now = _kickoff.Utc.AddHours(3);

    [Fact]
    public void Create_Finished_KeepsKickoffAndScore()
    {
        var state = SourceMatchState.Create(SourceMatchStatus.Finished, _kickoff, Make.ScoreOf(2, 1), _now).ShouldSucceed();

        state.Status.ShouldBe(SourceMatchStatus.Finished);
        state.Kickoff.ShouldBe(_kickoff);
        state.Score.ShouldBe(Make.ScoreOf(2, 1));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void Create_FinishedAroundNow_NeedsKickoffBeforeNow(int ticksFromNow, bool expected)
    {
        // まだ始まっていない試合に結果が付いていたら、取得元の誤りなので取り込まない（キックオフちょうども始まっていない）
        var kickoff = KickoffTime.From(_now.AddTicks(ticksFromNow));

        var state = SourceMatchState.Create(SourceMatchStatus.Finished, kickoff, Make.ScoreOf(0, 0), _now);

        if (expected)
        {
            state.ShouldSucceed();
        }
        else
        {
            state.ShouldFailWith(ImportErrors.FinishedBeforeKickoff);
        }
    }

    [Fact]
    public void Create_FinishedWithoutKickoff_Fails() =>
        SourceMatchState.Create(SourceMatchStatus.Finished, null, Make.ScoreOf(2, 1), _now).ShouldFailWith(ImportErrors.FinishedWithoutKickoff);

    [Fact]
    public void Create_FinishedWithoutKickoffAndScore_FailsOnKickoff() =>
        SourceMatchState.Create(SourceMatchStatus.Finished, null, null, _now).ShouldFailWith(ImportErrors.FinishedWithoutKickoff);

    [Fact]
    public void Create_FinishedWithoutScore_Fails() =>
        SourceMatchState.Create(SourceMatchStatus.Finished, _kickoff, null, _now).ShouldFailWith(ImportErrors.FinishedWithoutScore);

    [Theory]
    [InlineData(SourceMatchStatus.Scheduled)]
    [InlineData(SourceMatchStatus.InProgress)]
    [InlineData(SourceMatchStatus.Postponed)]
    [InlineData(SourceMatchStatus.Suspended)]
    public void Create_NotFinished_DropsScoreAndKeepsKickoff(SourceMatchStatus status)
    {
        // 試合中や中断のときの途中のスコアは使わない。キックオフが今より後でもよい
        var later = KickoffTime.From(_now.AddDays(7));

        var state = SourceMatchState.Create(status, later, Make.ScoreOf(1, 0), _now).ShouldSucceed();

        state.Status.ShouldBe(status);
        state.Kickoff.ShouldBe(later);
        state.Score.ShouldBeNull();
    }

    [Theory]
    [InlineData(SourceMatchStatus.Scheduled)]
    [InlineData(SourceMatchStatus.InProgress)]
    [InlineData(SourceMatchStatus.Postponed)]
    [InlineData(SourceMatchStatus.Suspended)]
    public void Create_NotFinishedWithoutKickoff_Succeeds(SourceMatchStatus status) =>
        SourceMatchState.Create(status, null, null, _now).ShouldSucceed().Kickoff.ShouldBeNull();

    [Fact]
    public void Create_UndefinedStatus_Throws() =>
        Should.Throw<ArgumentOutOfRangeException>(() => SourceMatchState.Create((SourceMatchStatus)99, _kickoff, null, _now))
            .ParamName.ShouldBe("status");
}
