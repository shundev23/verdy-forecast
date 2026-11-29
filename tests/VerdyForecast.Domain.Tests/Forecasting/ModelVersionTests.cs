using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Forecasting;

/// <summary>試合の予想に使うモデルのバージョンの選び方（締め切りがキックオフ以前で、いちばん新しいもの）。</summary>
public class ModelVersionTests
{
    private static readonly DateTimeOffset _kickoff = new(2026, 12, 5, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SelectFor_CutoffEqualToKickoff_IsChosen()
    {
        var version = VersionOf("v1", _kickoff);

        ModelVersion.SelectFor(KickoffTime.From(_kickoff), [version]).ShouldBe(version);
    }

    [Fact]
    public void SelectFor_CutoffOneSecondAfterKickoff_IsNotChosenEvenIfNewest()
    {
        var valid = VersionOf("v1", _kickoff.AddDays(-30));
        var tooLate = VersionOf("v2", _kickoff.AddSeconds(1));

        ModelVersion.SelectFor(KickoffTime.From(_kickoff), [valid, tooLate]).ShouldBe(valid);
    }

    [Fact]
    public void SelectFor_PicksLatestCutoffNotAfterKickoff()
    {
        var oldest = VersionOf("a", _kickoff.AddDays(-30));
        var latest = VersionOf("b", _kickoff.AddDays(-10));
        var middle = VersionOf("c", _kickoff.AddDays(-20));

        ModelVersion.SelectFor(KickoffTime.From(_kickoff), [oldest, latest, middle]).ShouldBe(latest);
    }

    [Fact]
    public void SelectFor_SameCutoff_PicksLaterNameByOrdinal()
    {
        // 序数で比べるので、"B"（0x42）より "a"（0x61）が後（文化に合わせた比べ方だと、逆になる）
        var upper = VersionOf("B", _kickoff.AddDays(-10));
        var lower = VersionOf("a", _kickoff.AddDays(-10));

        ModelVersion.SelectFor(KickoffTime.From(_kickoff), [lower, upper]).ShouldBe(lower);
        ModelVersion.SelectFor(KickoffTime.From(_kickoff), [upper, lower]).ShouldBe(lower);
    }

    [Fact]
    public void SelectFor_OnlyCutoffsAfterKickoff_ReturnsNull() =>
        ModelVersion.SelectFor(KickoffTime.From(_kickoff), [VersionOf("v1", _kickoff.AddTicks(1))]).ShouldBeNull();

    [Fact]
    public void SelectFor_NoVersions_ReturnsNull() =>
        ModelVersion.SelectFor(KickoffTime.From(_kickoff), []).ShouldBeNull();

    private static ModelVersion VersionOf(string name, DateTimeOffset cutoff) =>
        ModelVersion.Create(
            Make.NameOf(name),
            EloSettings.Default,
            GoalModelCoefficients.Create(0.3, 0.1, 0.12).ShouldSucceed(),
            KickoffTime.From(cutoff));
}
