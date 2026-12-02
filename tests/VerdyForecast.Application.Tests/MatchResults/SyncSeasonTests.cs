using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Tests.MatchResults;

/// <summary>
/// シーズンを取り込んで計算し直す入口（3-2c）。取得元から受け取るのは、ScheduleScenario と同じ形の 2026-27 シーズン
/// （11月21日: ヴェルディ 2-0 ほかのチーム、11月22日: 相手 1-1 新しいチーム1、12月5日: ヴェルディ 対 相手（取得元での ID は match-10。予定）、
/// 12月12日: ほかのチーム 対 ヴェルディ（予定））。モデルのバージョンは「v1」。時計は 12月5日の試合の1日前。
/// </summary>
public class SyncSeasonTests
{
    private static readonly Season _season = Season.Create(SourceData.Season).ShouldSucceed();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_ImportsAndRecomputesEverything_SavesOnce()
    {
        var harness = CreateHarness();
        AddSeason(harness, includeVerdy: true);

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        (sync.Import.Outcome, sync.Import.AddedTeams, sync.Import.AddedMatches).ShouldBe((StageOutcome.Changed, 1, 4));
        sync.Ratings.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        var forecast = sync.Forecast.ShouldNotBeNull();
        forecast.Outcome.ShouldBe(StageOutcome.Changed);
        forecast.Forecast.ShouldNotBeNull().MatchId.ShouldBe((await harness.Matches.FindByExternalIdAsync(SourceData.MatchId(10), Ct)).ShouldNotBeNull().Id);

        // 11月21日の試合（終わったヴェルディの試合）を答え合わせした
        sync.Evaluation.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        harness.Evaluations.Items.ShouldNotBeEmpty();
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_VerdyStillMissingAfterImport_SkipsForecastAndEvaluation()
    {
        // ヴェルディが J1 にいない過去のシーズンだけを入れた。予想と答え合わせは呼ばない（失敗にしない）。レーティングは計算し直す
        var harness = CreateHarness(registerVerdy: false);
        AddSeason(harness, includeVerdy: false);

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        sync.Import.Outcome.ShouldBe(StageOutcome.Changed);
        sync.Ratings.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        sync.Forecast.ShouldBeNull();
        sync.Evaluation.ShouldBeNull();
        harness.Forecasts.Items.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_VerdyRegisteredButNotInSeason_StillRunsForecastAndEvaluation()
    {
        // ヴェルディのチームがあれば、取り込んだシーズンにヴェルディの試合がなくても呼ぶ（過去のシーズンを入れると、リーグ平均の頻度や、
        // 次の試合の予想の Elo の計算を始めたシーズンが変わるため）。ここでは、ヴェルディの試合がないので、どちらも「することがない」
        var harness = CreateHarness();
        AddSeason(harness, includeVerdy: false);

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        sync.Forecast.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Skipped);
        sync.Evaluation.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Skipped);
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_OnlyImportChanges_SavesOnceWithNewKickoff()
    {
        // 12月12日の試合（match-11）の日時だけが変わった。レーティング、予想、答え合わせは変わらないが、取り込みの変更を保存する
        // （試合を直接変えるので、保存の時点の日時を確かめる）
        var harness = CreateHarness();
        AddSeason(harness, includeVerdy: true);
        (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();
        harness.ResetSaveCount();
        var moved = Harness.Kickoff.AddDays(8);
        harness.Source.Matches[3] = SourceData.Scheduled(11, moved, SourceData.OtherTeam, SourceData.Verdy);
        var match11 = (await harness.Matches.FindByExternalIdAsync(SourceData.MatchId(11), Ct)).ShouldNotBeNull();
        DateTimeOffset? kickoffAtSave = null;
        harness.Database.OnSaving = () => kickoffAtSave = match11.Kickoff.Utc;

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        (sync.Import.Outcome, sync.Import.ChangedMatches).ShouldBe((StageOutcome.Changed, 1));
        (sync.Ratings!.Outcome, sync.Forecast!.Outcome, sync.Evaluation!.Outcome)
            .ShouldBe((StageOutcome.Unchanged, StageOutcome.Unchanged, StageOutcome.Unchanged));
        harness.Database.SaveCount.ShouldBe(1);
        kickoffAtSave.ShouldBe(moved);
    }

    [Fact]
    public async Task Execute_NullSeason_ThrowsWithoutCallingSource()
    {
        var harness = CreateHarness();

        (await Should.ThrowAsync<ArgumentNullException>(() => harness.SyncSeason().ExecuteAsync(null!, Ct))).ParamName.ShouldBe("season");

        harness.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_VerdyAddedByImport_RunsForecastAndEvaluation()
    {
        // ヴェルディのチームは、取り込みで足したばかり（保存の前）でも見つかる（3-1 のポートの約束）
        var harness = CreateHarness(registerVerdy: false);
        AddSeason(harness, includeVerdy: true);

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        sync.Import.AddedTeams.ShouldBe(2);
        sync.Forecast.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        sync.Evaluation.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_NotImported_RunsNoStageAndSavesNothing()
    {
        var harness = CreateHarness();
        AddSeason(harness, includeVerdy: true);
        harness.Source.FetchError = PortErrors.SourceUnavailable;

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        (sync.Import.Outcome, sync.Import.NotImportedReason).ShouldBe((StageOutcome.Skipped, PortErrors.SourceUnavailable));
        (sync.Ratings, sync.Forecast, sync.Evaluation).ShouldBe((null, null, null));
        harness.TeamRatings.ReplaceCount.ShouldBe(0);
        harness.Database.SaveCount.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_StageFails_SavesNothingIncludingImport()
    {
        // 日程の誤り（前のシーズンの試合が、取り込むシーズンの開幕より後にある）で、レーティングの計算が失敗する。取り込みも保存しない
        var harness = CreateHarness();
        ScheduleScenario.AddOutOfOrderPreviousSeason(harness);
        AddSeason(harness, includeVerdy: true);

        var result = await harness.SyncSeason().ExecuteAsync(_season, Ct);

        result.ShouldFailWith(RatingErrors.OutOfOrder);
        harness.Database.SaveCount.ShouldBe(0);
        harness.Forecasts.Items.ShouldBeEmpty();

        // 取得元からは形式の正しいデータを受け取れたので、取得を試した記録は「取れた」のまま（失敗には、呼ぶ側のログとアラートで気づく）
        harness.FetchLog.Attempts.ShouldHaveSingleItem().ErrorCode.ShouldBeNull();
    }

    [Fact]
    public async Task Execute_ForecastStageFails_SavesNothing()
    {
        // バージョンの係数の誤りで期待得点が上限を超え、予想の段階だけが失敗する（レーティングの段階は通る）。取り込みもレーティングも保存しない
        var harness = new Harness();
        harness.ModelVersions.Items.Add(
            Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart, coefficients: GoalModelCoefficients.Create(2.0, 0.1, 0.12).ShouldSucceed()));
        AddSeason(harness, includeVerdy: true);

        var result = await harness.SyncSeason().ExecuteAsync(_season, Ct);

        result.ShouldFailWith(ForecastErrors.InvalidExpectedGoals);
        harness.Database.SaveCount.ShouldBe(0);
        harness.TeamRatings.ReplaceCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_SameSeasonAgain_ChangesNothingWithoutSave()
    {
        var harness = CreateHarness();
        AddSeason(harness, includeVerdy: true);
        (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();
        harness.ResetSaveCount();

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        (sync.Import.Outcome, sync.Ratings!.Outcome, sync.Forecast!.Outcome, sync.Evaluation!.Outcome)
            .ShouldBe((StageOutcome.Unchanged, StageOutcome.Unchanged, StageOutcome.Unchanged, StageOutcome.Unchanged));
        harness.Database.SaveCount.ShouldBe(0);
    }

    [Theory]
    [InlineData("ratings")]
    [InlineData("forecast")]
    [InlineData("evaluation")]
    public async Task Execute_OnlyOneLaterStageChanges_SavesOnce(string stage)
    {
        // どれか1つの段階の結果だけが変わっても、保存する（どの段階の変更も、保存の条件から落とさない）。
        // 保存してある、その段階の記録だけを消すと、もう一度呼んだときに、その段階だけが変わる
        var harness = CreateHarness();
        AddSeason(harness, includeVerdy: true);
        (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();
        switch (stage)
        {
            case "ratings":
                harness.TeamRatings.Items.Clear();
                break;
            case "forecast":
                harness.Forecasts.Items.Clear();
                break;
            default:
                harness.Evaluations.Items.Clear();
                break;
        }

        harness.ResetSaveCount();

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        (sync.Import.Outcome, sync.Ratings!.Outcome, sync.Forecast!.Outcome, sync.Evaluation!.Outcome).ShouldBe((
            StageOutcome.Unchanged,
            stage == "ratings" ? StageOutcome.Changed : StageOutcome.Unchanged,
            stage == "forecast" ? StageOutcome.Changed : StageOutcome.Unchanged,
            stage == "evaluation" ? StageOutcome.Changed : StageOutcome.Unchanged));
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_VerdyStillMissingAndNothingChanged_DoesNotSave()
    {
        // ヴェルディのチームがまだなく（予想と答え合わせを呼ばない）、取り込みもレーティングも変わらないときは、保存しない
        var harness = CreateHarness(registerVerdy: false);
        AddSeason(harness, includeVerdy: false);
        (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();
        harness.ResetSaveCount();

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        (sync.Import.Outcome, sync.Ratings!.Outcome, sync.Forecast, sync.Evaluation)
            .ShouldBe((StageOutcome.Unchanged, StageOutcome.Unchanged, null, null));
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_OnlyLaterStagesChange_SavesOnce()
    {
        // 取り込みは前と同じでも、あとからバージョンを登録したので、レーティングと予想が変わる（4-7 のあとに呼んだとき）
        var harness = new Harness();
        AddSeason(harness, includeVerdy: true);
        (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart));
        harness.ResetSaveCount();

        var sync = (await harness.SyncSeason().ExecuteAsync(_season, Ct)).ShouldSucceed();

        sync.Import.Outcome.ShouldBe(StageOutcome.Unchanged);
        sync.Forecast.ShouldNotBeNull().Outcome.ShouldBe(StageOutcome.Changed);
        harness.Database.SaveCount.ShouldBe(1);
    }

    private static Harness CreateHarness(bool registerVerdy = true)
    {
        var harness = new Harness(registerVerdy);
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart));
        return harness;
    }

    // includeVerdy が false なら、ヴェルディの代わりに新しいチーム2が出る（ヴェルディが J1 にいないシーズン）
    private static void AddSeason(Harness harness, bool includeVerdy)
    {
        var verdy = includeVerdy ? SourceData.Verdy : SourceData.NewTeam(2);
        harness.Source.Matches.AddRange(
        [
            SourceData.Finished(1, ScheduleScenario.FirstResultKickoff, verdy, SourceData.OtherTeam, 2, 0),
            SourceData.Finished(2, ScheduleScenario.FirstResultKickoff.AddDays(1), SourceData.Opponent, SourceData.NewTeam(1), 1, 1),
            SourceData.Scheduled(10, Harness.Kickoff, verdy, SourceData.Opponent),
            SourceData.Scheduled(11, Harness.Kickoff.AddDays(7), SourceData.OtherTeam, verdy),
        ]);
    }
}
