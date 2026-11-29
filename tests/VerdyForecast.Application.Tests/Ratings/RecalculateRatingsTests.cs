using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ratings;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Tests.Ratings;

/// <summary>日程は ScheduleScenario（終わった試合は2つ）。モデルのバージョンは「v1」（既定の Elo）と「v2」（K = 30）。</summary>
public class RecalculateRatingsTests
{
    private static readonly Name _v1 = Make.NameOf("v1");
    private static readonly Name _v2 = Make.NameOf("v2");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_FirstTime_ReplacesEveryVersionAndSavesOnce()
    {
        var harness = HarnessWithTwoVersions();

        var recalculation = (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();

        recalculation.Outcome.ShouldBe(StageOutcome.Changed);
        recalculation.ReplacedVersions.ShouldBe([_v1, _v2]);
        recalculation.SkipReason.ShouldBeNull();
        harness.TeamRatings.Items[_v1].ShouldBe(ExpectedChanges(harness, EloSettings.Default));
        harness.TeamRatings.Items[_v1].Select(c => c.MatchId.Value).ShouldBe([1, 2]);
        harness.TeamRatings.Items[_v2].ShouldNotBe(harness.TeamRatings.Items[_v1]); // K が違うので、値が違う
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_SameDataAgain_IsUnchangedWithoutSave()
    {
        var harness = HarnessWithTwoVersions();
        (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();
        harness.ResetSaveCount();

        var recalculation = (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();

        recalculation.Outcome.ShouldBe(StageOutcome.Unchanged);
        recalculation.ReplacedVersions.ShouldBeEmpty();
        harness.TeamRatings.ReplaceCount.ShouldBe(2);
        harness.Database.SaveCount.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_ScoreCorrected_ReplacesAgain()
    {
        var harness = HarnessWithTwoVersions();
        (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();
        harness.Matches.Items.Single(m => m.Id.Value == 1).RecordResult(Score.Create(1, 0).ShouldSucceed()).ShouldSucceed();
        harness.ResetSaveCount();

        var recalculation = (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();

        recalculation.Outcome.ShouldBe(StageOutcome.Changed);
        recalculation.ReplacedVersions.ShouldBe([_v1, _v2]);
        harness.TeamRatings.Items[_v1].ShouldBe(ExpectedChanges(harness, EloSettings.Default));
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_VersionsListedOutOfNameOrder_ReportsReplacedVersionsInNameOrder()
    {
        var harness = ScheduleScenario.Create();
        harness.ModelVersions.Items.Insert(0, Make.ModelVersionOf("v2", ScheduleScenario.SeasonStart, EloSettings.Create(30, 50, 0.8).ShouldSucceed()));

        var recalculation = (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();

        recalculation.ReplacedVersions.ShouldBe([_v1, _v2]);
    }

    [Fact]
    public async Task Execute_VersionAdded_ReplacesOnlyThatVersion()
    {
        var harness = HarnessWithTwoVersions();
        (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v3", ScheduleScenario.SeasonStart, EloSettings.Create(10, 0, 1).ShouldSucceed()));

        var recalculation = (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();

        recalculation.ReplacedVersions.ShouldBe([Make.NameOf("v3")]);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Execute_FinishedMatchAroundNow_AppliesOnlyMatchesNotAfterNow(int kickoffSecondsFromNow, bool applied)
    {
        // 反映するのは、キックオフが今以前の、終わった試合（キックオフが今より後なのにスコアがある試合は、取り込みの誤り）
        var harness = HarnessWithTwoVersions();
        var now = harness.Clock.GetUtcNow();
        harness.SeedMatch(30, now.AddSeconds(kickoffSecondsFromNow), Harness.OtherTeam, ScheduleScenario.Team4, (1, 0));

        (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();

        harness.TeamRatings.Items[_v1].Select(c => c.MatchId.Value).Contains(30).ShouldBe(applied);
    }

    // ---- することがない（失敗にしない） ----

    [Fact]
    public async Task Execute_NoVersions_IsSkipped()
    {
        var harness = ScheduleScenario.Create();
        harness.ModelVersions.Items.Clear();

        var recalculation = (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();

        recalculation.Outcome.ShouldBe(StageOutcome.Skipped);
        recalculation.SkipReason.ShouldBe(RatingsSkipReason.NoModelVersions);
        harness.TeamRatings.ReplaceCount.ShouldBe(0);
        harness.Database.SaveCount.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_NoMatches_IsSkipped()
    {
        var harness = new Harness();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart));

        var recalculation = (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();

        recalculation.Outcome.ShouldBe(StageOutcome.Skipped);
        recalculation.SkipReason.ShouldBe(RatingsSkipReason.NoMatches);
        harness.Database.SaveCount.ShouldBe(0);
    }

    // ---- 失敗 ----

    [Fact]
    public async Task Execute_DataInWrongOrder_FailsWithoutReplacingAnything()
    {
        var harness = HarnessWithTwoVersions();
        (await harness.RecalculateRatings().ExecuteAsync(Ct)).ShouldSucceed();
        var before = harness.TeamRatings.Items.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        ScheduleScenario.AddOutOfOrderPreviousSeason(harness);
        harness.ResetSaveCount();

        var result = await harness.RecalculateRatings().ExecuteAsync(Ct);

        result.ShouldFailWith(RatingErrors.OutOfOrder);
        harness.TeamRatings.ReplaceCount.ShouldBe(2);
        harness.TeamRatings.Items[_v1].ShouldBe(before[_v1]);
        harness.TeamRatings.Items[_v2].ShouldBe(before[_v2]);
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    // ---- 保存しない段階 ----

    [Fact]
    public async Task Stage_ReplacesWithoutSaving()
    {
        var harness = HarnessWithTwoVersions();

        var recalculation = (await harness.RecalculateRatings().StageAsync(Ct)).ShouldSucceed();

        recalculation.Outcome.ShouldBe(StageOutcome.Changed);
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(2);
    }

    private static Harness HarnessWithTwoVersions()
    {
        var harness = ScheduleScenario.Create();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v2", ScheduleScenario.SeasonStart, EloSettings.Create(30, 50, 0.8).ShouldSucceed()));
        return harness;
    }

    // Domain の手順（EloReplay）で、今の時点までを計算し直した値
    private static IReadOnlyList<RatingChange> ExpectedChanges(Harness harness, EloSettings elo)
    {
        var schedule = harness.Matches.Items;
        var lastSeason = EloReplay.SeasonsOf(schedule)[^1].Season;
        return EloReplay.Run(schedule, elo, lastSeason, harness.Clock.GetUtcNow()).ShouldSucceed().Changes;
    }
}
