using VerdyForecast.Application.Common;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Tests.Predictions;

/// <summary>
/// 「モデルの予想を見る」操作（脅威モデルの T11）。日程は ScheduleScenario。時計は、次の試合（ID 10）のキックオフの1日前から始まる。
/// 見せられなかったときは、見せた日時も写しも残さず、何も保存しないことを毎回確かめる。
/// </summary>
public class RevealModelForecastTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- 見せる ----

    [Fact]
    public async Task Execute_NoForecastYet_CreatesForecastRecordsRevealAndSavesOnce()
    {
        var harness = await HarnessWithPredictionAsync();
        var atSave = WatchSave(harness);

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        // 保存の時点で、予想も見せた記録も入っている（保存のあとに記録すると、本番の DB には残らない）
        atSave.ModelRevealedAt.ShouldBe(Harness.Kickoff.AddDays(-1));
        atSave.Snapshot.ShouldNotBeNull();
        atSave.ForecastCount.ShouldBe(1);

        reveal.UnavailableReason.ShouldBeNull();
        var shown = reveal.Forecast.ShouldNotBeNull();
        var stored = harness.Forecasts.Items.ShouldHaveSingleItem();
        stored.MatchId.ShouldBe(ScheduleScenario.NextMatchId);
        shown.MatchId.ShouldBe(ScheduleScenario.NextMatchId);
        shown.Kickoff.ShouldBe(Harness.Kickoff);
        shown.VerdySide.ShouldBe(Side.Home);
        shown.ModelVersionName.ShouldBe(Make.NameOf("v1"));
        shown.CreatedAt.ShouldBe(stored.CreatedAt);
        shown.DataAsOf.ShouldBe(stored.DataAsOf);

        var prediction = harness.Predictions.Items.Single();
        prediction.ModelRevealedAt.ShouldBe(Harness.Kickoff.AddDays(-1));
        shown.ModelRevealedAt.ShouldBe(Harness.Kickoff.AddDays(-1));
        var snapshot = prediction.SnapshotAtModelReveal.ShouldNotBeNull();
        snapshot.Choice.ShouldBe(TeamOutcome.Win);
        snapshot.PredictedScore.ShouldBe(Make.TeamScoreOf(2, 1));

        // 予想と見せた記録を、1回で保存する。見せたことは監査ログに入れない（T14）
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_VerdyHome_ReturnsProbabilitiesAndTopFiveScoresOfStoredForecast()
    {
        var harness = await HarnessWithPredictionAsync();

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        var stored = harness.Forecasts.Items.Single();
        shown.Probabilities.Win.ShouldBe(stored.Outcomes.HomeWin);
        shown.Probabilities.Draw.ShouldBe(stored.Outcomes.Draw);
        shown.Probabilities.Loss.ShouldBe(stored.Outcomes.AwayWin);
        shown.TopScores.ShouldBe(
            [.. stored.Distribution.MostLikely(5).Select(s => new VerdyScoreProbability(s.Score.ToTeamScore(Side.Home), s.Probability))]);
        shown.TopScores[0].Score.ShouldBe(stored.MostLikelyScore.ToTeamScore(Side.Home));
    }

    [Fact]
    public async Task Execute_VerdyAway_TurnsProbabilitiesAndScoresToVerdysView()
    {
        // ID 11（ほかのチーム 対 ヴェルディ）は、ID 10 のキックオフのあとに次の試合になる
        var harness = ScheduleScenario.Create();
        harness.SetClockToKickoff(1);
        await SavePredictionAsync(harness, ScheduleScenario.FollowingMatchId, TeamOutcome.Loss, 0, 1);
        harness.ResetSaveCount();

        var shown = (await harness.RevealModelForecast().ExecuteAsync(ScheduleScenario.FollowingMatchId, Ct))
            .ShouldSucceed().Forecast.ShouldNotBeNull();

        var stored = harness.Forecasts.Items.ShouldHaveSingleItem();
        stored.Outcomes.HomeWin.ShouldNotBe(stored.Outcomes.AwayWin); // 向きを間違えたら分かるように
        shown.VerdySide.ShouldBe(Side.Away);
        shown.Probabilities.Win.ShouldBe(stored.Outcomes.AwayWin);
        shown.Probabilities.Draw.ShouldBe(stored.Outcomes.Draw);
        shown.Probabilities.Loss.ShouldBe(stored.Outcomes.HomeWin);
        shown.TopScores.ShouldBe(
            [.. stored.Distribution.MostLikely(5).Select(s => new VerdyScoreProbability(s.Score.ToTeamScore(Side.Away), s.Probability))]);
        shown.TopScores[0].Score.ShouldBe(stored.MostLikelyScore.ToTeamScore(Side.Away));
    }

    [Fact]
    public async Task Execute_ForecastAlreadyStored_ShowsItWithoutCreatingAnother()
    {
        // 予想を作ったあとに相手の試合の結果が入っても、見る操作では作り直さない（予想がないときだけ作る。3-2b で決めたこと）
        var harness = await HarnessWithPredictionAsync();
        var stored = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.SeedMatch(3, Harness.Kickoff.AddDays(-2), Harness.Opponent, ScheduleScenario.Team4, (3, 0));
        harness.ResetSaveCount();
        harness.Clock.Advance(TimeSpan.FromHours(1));
        var atSave = WatchSave(harness);

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        harness.Forecasts.Items.ShouldHaveSingleItem().ShouldBeSameAs(stored);
        shown.CreatedAt.ShouldBe(stored.CreatedAt);
        shown.ModelRevealedAt.ShouldBe(Harness.Kickoff.AddDays(-1).AddHours(1));
        harness.Predictions.Items.Single().ModelRevealedAt.ShouldBe(Harness.Kickoff.AddDays(-1).AddHours(1));
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);

        // 変わったのは見せた記録だけなので、保存の時点で入っていることを確かめる
        atSave.ModelRevealedAt.ShouldBe(Harness.Kickoff.AddDays(-1).AddHours(1));
        atSave.Snapshot.ShouldNotBeNull();
    }

    [Fact]
    public async Task Execute_SecondTime_KeepsFirstRevealAndSavesNothing()
    {
        var harness = await HarnessWithPredictionAsync();
        var first = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.ResetSaveCount();
        harness.Clock.Advance(TimeSpan.FromHours(1));

        var second = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        second.ModelRevealedAt.ShouldBe(first.ModelRevealedAt);
        second.CreatedAt.ShouldBe(first.CreatedAt);
        harness.Predictions.Items.Single().ModelRevealedAt.ShouldBe(first.ModelRevealedAt);
        harness.Forecasts.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_ThenPredictionChanged_SnapshotKeepsPredictionBeforeReveal()
    {
        var harness = await HarnessWithPredictionAsync();
        (await RevealAsync(harness)).ShouldSucceed();
        harness.Clock.Advance(TimeSpan.FromMinutes(10));

        await SavePredictionAsync(harness, ScheduleScenario.NextMatchId, TeamOutcome.Draw, 1, 1);

        var prediction = harness.Predictions.Items.Single();
        prediction.ChangedAfterModelRevealed.ShouldBeTrue();
        prediction.SnapshotAtModelReveal.ShouldNotBeNull().Choice.ShouldBe(TeamOutcome.Win);
    }

    [Fact]
    public async Task Execute_OneSecondBeforeKickoffWithoutForecast_CreatesAndShowsIt()
    {
        var harness = await HarnessWithPredictionAsync();
        harness.SetClockToKickoff(-1);

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        harness.Forecasts.Items.ShouldHaveSingleItem().CreatedAt.ShouldBe(Harness.Kickoff.AddSeconds(-1));
        harness.Predictions.Items.Single().ModelRevealedAt.ShouldBe(Harness.Kickoff.AddSeconds(-1));

        // キックオフの3時間前より後に作ったので、作った日時と材料の時点が違う（取り違えたら分かるように）
        shown.CreatedAt.ShouldBe(Harness.Kickoff.AddSeconds(-1));
        shown.DataAsOf.ShouldBe(Harness.Kickoff.AddHours(-3));
    }

    // ---- 参考値（評価手順書 9.2） ----

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Execute_ReferenceOnly_IsTheOppositeOfVersionBeatingBaselines(bool beatsBaselines, bool referenceOnly)
    {
        var harness = await HarnessWithPredictionAsync();
        harness.ModelVersions.Items[0] = Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart, beatsBaselines: beatsBaselines);

        (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull().IsReferenceOnly.ShouldBe(referenceOnly);
    }

    [Fact]
    public async Task Execute_BetterVersionRegisteredAfterForecast_ReturnsVerdictOfVersionUsed()
    {
        // 参考値の v1 で予想を作ったあとに、ベースラインに勝てた v2 を登録した（予想はまだ作り直していない）。
        // 見せるのは v1 で作った予想なので、v1 の判定を返す（新しいバージョンの判定を、古い予想に付けない）
        var harness = await HarnessWithPredictionAsync();
        harness.ModelVersions.Items[0] = Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart, beatsBaselines: false);
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v2", ScheduleScenario.SeasonStart.AddDays(1), beatsBaselines: true));

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        shown.ModelVersionName.ShouldBe(Make.NameOf("v1"));
        shown.IsReferenceOnly.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_ForecastMadeWithLaterVersion_ReturnsVerdictOfThatVersion()
    {
        // 参考値の v1 を先に、ベースラインに勝てた v2 をあとに登録した。予想は v2 で作るので、v2 の判定を返す（一覧の最初のものではない）
        var harness = await HarnessWithPredictionAsync();
        harness.ModelVersions.Items[0] = Make.ModelVersionOf("v1", ScheduleScenario.SeasonStart, beatsBaselines: false);
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v2", ScheduleScenario.SeasonStart.AddDays(1), beatsBaselines: true));

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        shown.ModelVersionName.ShouldBe(Make.NameOf("v2"));
        shown.IsReferenceOnly.ShouldBeFalse();
    }

    // ---- Elo の慣らしのシーズンの予想か（3-2b-3） ----

    [Fact]
    public async Task Execute_OnlyCurrentSeasonInDatabase_SaysBurnIn()
    {
        // 2026-27 しかないので、Elo を 2026-27 から計算した予想（答え合わせでモデルの評価に使わない）
        var harness = await HarnessWithPredictionAsync();

        (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull().IsBurnIn.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_PreviousSeasonInDatabase_IsNotBurnIn()
    {
        var harness = EvaluationScenario.Create();
        await SavePredictionAsync(harness, ScheduleScenario.NextMatchId, TeamOutcome.Win, 2, 1);

        (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull().IsBurnIn.ShouldBeFalse();
    }

    // ---- キックオフのあと（予想はもう変えられないので、キックオフより前に作った予想があれば見せる） ----

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Execute_AtOrAfterKickoffWithStoredForecast_ShowsItAndRecords(int secondsFromKickoff)
    {
        var harness = await HarnessWithPredictionAsync();
        var stored = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.ResetSaveCount();
        harness.SetClockToKickoff(secondsFromKickoff);

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        shown.CreatedAt.ShouldBe(stored.CreatedAt);
        shown.ModelRevealedAt.ShouldBe(Harness.Kickoff.AddSeconds(secondsFromKickoff));
        harness.Predictions.Items.Single().ModelRevealedAt.ShouldBe(Harness.Kickoff.AddSeconds(secondsFromKickoff));
        harness.Forecasts.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Execute_AtOrAfterKickoffWithoutForecast_DoesNotCreateOne(int secondsFromKickoff)
    {
        var harness = await HarnessWithPredictionAsync();
        harness.SetClockToKickoff(secondsFromKickoff);

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.NoForecast);
        harness.Forecasts.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_FinishedMatch_ShowsLastForecastBeforeKickoff()
    {
        var harness = await HarnessWithPredictionAsync();
        var stored = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.SetClockToKickoff(3 * 3600);
        NextMatch(harness).RecordResult(Score.Create(1, 0).ShouldSucceed()).ShouldSucceed();
        harness.ResetSaveCount();

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        // 自分の予想がある終了した試合では、今までどおり、初めて見せた日時を記録して返す
        shown.CreatedAt.ShouldBe(stored.CreatedAt);
        shown.ModelRevealedAt.ShouldBe(Harness.Kickoff.AddHours(3));
        harness.Predictions.Items.Single().ModelRevealedAt.ShouldBe(Harness.Kickoff.AddHours(3));
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_KickoffMovedEarlier_DoesNotShowForecastMadeAfterNewKickoff()
    {
        // 予想は12月4日 05:00 に作った。そのあと、キックオフが12月4日 00:00 に早まった（取り込みの訂正）。今は12月4日 06:00
        var harness = await HarnessWithPredictionAsync();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        NextMatch(harness).Reschedule(KickoffTime.From(Harness.Kickoff.AddDays(-1).AddHours(-5))).ShouldSucceed();
        harness.Clock.Advance(TimeSpan.FromHours(1));
        harness.ResetSaveCount();

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.NoForecast);
    }

    [Fact]
    public async Task Execute_AfterKickoffWithTwoForecasts_ShowsLaterOne()
    {
        // 12月4日 05:00 に1つ目を作り、相手の試合の結果が遅れて入ったあとの 06:00 に2つ目を作った。キックオフのあとは、新しいほうを見せる
        var harness = await HarnessWithPredictionAsync();
        var first = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.SeedMatch(3, Harness.Kickoff.AddDays(-2), Harness.Opponent, ScheduleScenario.Team4, (3, 0));
        harness.Clock.Advance(TimeSpan.FromHours(1));
        var second = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        second.ShouldNotBeSameAs(first);
        harness.SetClockToKickoff(3600);
        harness.ResetSaveCount();

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        shown.CreatedAt.ShouldBe(second.CreatedAt);
        shown.CreatedAt.ShouldNotBe(first.CreatedAt);
    }

    [Fact]
    public async Task Execute_FinishedWhileStoredKickoffIsStillAhead_ShowsStoredForecastWithoutCreating()
    {
        // キックオフの訂正が届かず、DB のキックオフはまだ先だが、試合は終わった。終わった試合は、キックオフのあとと同じ扱い
        var harness = await HarnessWithPredictionAsync();
        var stored = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.SetClockToKickoff(-7200);
        NextMatch(harness).RecordResult(Score.Create(0, 2).ShouldSucceed()).ShouldSucceed();
        harness.ResetSaveCount();

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        shown.CreatedAt.ShouldBe(stored.CreatedAt);
        harness.Forecasts.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(1);
    }

    [Fact]
    public async Task Execute_FinishedWhileStoredKickoffIsStillAheadWithoutForecast_DoesNotCreateOne()
    {
        var harness = await HarnessWithPredictionAsync();
        harness.SetClockToKickoff(-7200);
        NextMatch(harness).RecordResult(Score.Create(0, 2).ShouldSucceed()).ShouldSucceed();

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.NoForecast);
        harness.Forecasts.Items.ShouldBeEmpty();
    }

    // ---- 終了した試合では、自分の予想がなくても見せる（作業指示書 3-2d） ----

    [Theory]
    [InlineData(3 * 3600)]
    [InlineData(-7200)]
    public async Task Execute_FinishedMatchWithoutPrediction_ShowsForecastAndRecordsNothing(int secondsFromKickoff)
    {
        // もう予想を入れられないので、自分の予想がなくても見せる。記録するもの（自分の予想）がないので、何も保存しない。
        // 「終了」かどうかで決め、キックオフの時刻では決めない（キックオフの訂正が届かず、DB のキックオフがまだ先のまま終わった試合も見せる）
        var harness = ScheduleScenario.Create();
        var stored = (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull();
        harness.SetClockToKickoff(secondsFromKickoff);
        NextMatch(harness).RecordResult(Score.Create(1, 0).ShouldSucceed()).ShouldSucceed();
        harness.ResetSaveCount();

        var shown = (await RevealAsync(harness)).ShouldSucceed().Forecast.ShouldNotBeNull();

        shown.CreatedAt.ShouldBe(stored.CreatedAt);
        shown.Probabilities.ShouldBe(stored.Outcomes.ForTeam(Side.Home));
        shown.ModelVersionName.ShouldBe(Make.NameOf("v1"));
        shown.ModelRevealedAt.ShouldBeNull();
        harness.Predictions.Items.ShouldBeEmpty();
        harness.Forecasts.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_FinishedMatchWithoutPredictionOrForecast_IsUnavailableAndCreatesNothing()
    {
        // 終了した試合でも、キックオフより前に作った予想がなければ見せない（あとから作ることはしない）
        var harness = ScheduleScenario.Create();
        harness.SetClockToKickoff(3 * 3600);
        NextMatch(harness).RecordResult(Score.Create(1, 0).ShouldSucceed()).ShouldSucceed();

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.NoForecast);
        harness.Forecasts.Items.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(UnfinishedState.AtKickoff)]
    [InlineData(UnfinishedState.AfterKickoff)]
    [InlineData(UnfinishedState.PostponedAfterKickoff)]
    [InlineData(UnfinishedState.SuspendedAfterKickoff)]
    [InlineData(UnfinishedState.RescheduledAfterPostponement)]
    public async Task Execute_UnfinishedMatchWithoutPrediction_FailsEvenWithStoredForecast(UnfinishedState state)
    {
        // 終了していない試合は、キックオフを過ぎていても、自分の予想がなければ見せない
        // （延期した試合は、日時を決め直すと、また予想を入れられるようになるため。「終了」かどうかで決める）
        var harness = ScheduleScenario.Create();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        var match = NextMatch(harness);
        harness.SetClockToKickoff(state == UnfinishedState.AtKickoff ? 0 : 3600);
        switch (state)
        {
            case UnfinishedState.PostponedAfterKickoff:
                match.Postpone().ShouldSucceed();
                break;
            case UnfinishedState.SuspendedAfterKickoff:
                match.Suspend().ShouldSucceed();
                break;
            case UnfinishedState.RescheduledAfterPostponement:
                match.Postpone().ShouldSucceed();
                match.Reschedule(KickoffTime.From(Harness.Kickoff.AddDays(7))).ShouldSucceed();
                break;
        }

        harness.ResetSaveCount();

        (await RevealAsync(harness)).ShouldFailWith(ApplicationErrors.PredictionNotFound);

        harness.Forecasts.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_FinishedOtherTeamsMatchWithoutPrediction_Fails()
    {
        // 終了した試合でも、ヴェルディの試合でなければ見せない（モデルの予想は、ヴェルディの試合にしか作らない）
        var harness = ScheduleScenario.Create();
        var match = harness.SeedMatch(70, Harness.Kickoff.AddDays(-3), Harness.Opponent, Harness.OtherTeam, (2, 2));

        (await harness.RevealModelForecast().ExecuteAsync(match.Id, Ct)).ShouldFailWith(PredictionErrors.NotVerdyMatch);

        ShouldHaveRecordedNothing(harness);
    }

    // ---- 見せられない（何も記録しない） ----

    [Fact]
    public async Task Execute_NotNextMatchBeforeKickoff_RecordsNothing()
    {
        // ID 11 の予想を入れてあるが、今の次の試合は ID 10
        var harness = ScheduleScenario.Create();
        await SavePredictionAsync(harness, ScheduleScenario.FollowingMatchId, TeamOutcome.Win, 1, 0);
        harness.ResetSaveCount();

        var reveal = (await harness.RevealModelForecast().ExecuteAsync(ScheduleScenario.FollowingMatchId, Ct)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.NotNextMatch);
        harness.Forecasts.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_RescheduledToLaterWithStoredForecast_RecordsNothing()
    {
        // 予想を作ったあとに ID 10 が2週間後に変わり、次の試合ではなくなった（古い画面から押したとき）。予想はあるが見せない
        var harness = await HarnessWithPredictionAsync();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        NextMatch(harness).Reschedule(KickoffTime.From(Harness.Kickoff.AddDays(14))).ShouldSucceed();
        harness.ResetSaveCount();

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.NotNextMatch);
        harness.Forecasts.Items.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Execute_PostponedWithStoredForecast_RecordsNothing()
    {
        var harness = await HarnessWithPredictionAsync();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        NextMatch(harness).Postpone().ShouldSucceed();
        harness.ResetSaveCount();

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.Postponed);
    }

    [Fact]
    public async Task Execute_PostponedAfterKickoffWithStoredForecast_RecordsNothing()
    {
        // 試合が始まってから中断して、延期として取り込んだ。日時を決め直すと予想をまた変えられるので、キックオフのあとでも見せない
        var harness = await HarnessWithPredictionAsync();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.SetClockToKickoff(3600);
        NextMatch(harness).Postpone().ShouldSucceed();
        harness.ResetSaveCount();

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.Postponed);
    }

    [Fact]
    public async Task Execute_NoModelVersion_RecordsNothing()
    {
        var harness = await HarnessWithPredictionAsync();
        harness.ModelVersions.Items.Clear();

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.NoModelVersion);
        harness.Forecasts.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_KickoffReachedWhileCreating_RecordsNothing()
    {
        // 時計を読むたびに1秒進める。次の試合だと確かめたのはキックオフの1秒前だが、予想を作ったのはキックオフちょうどになる
        var harness = await HarnessWithPredictionAsync();
        harness.SetClockToKickoff(-1);
        harness.Clock.AutoAdvanceAmount = TimeSpan.FromSeconds(1);

        var reveal = (await RevealAsync(harness)).ShouldSucceed();

        ShouldBeUnavailable(harness, reveal, RevealUnavailableReason.KickoffReached);
        harness.Forecasts.Items.ShouldBeEmpty();
    }

    // ---- 失敗（何も記録しない） ----

    [Fact]
    public async Task Execute_MatchNotFound_Fails()
    {
        var harness = ScheduleScenario.Create();

        (await harness.RevealModelForecast().ExecuteAsync(new MatchId(99), Ct)).ShouldFailWith(ApplicationErrors.MatchNotFound);
    }

    [Fact]
    public async Task Execute_NoPrediction_FailsWithoutCreatingForecast()
    {
        // 自分の予想がなければ、モデルの予想は返さない（T11。終了した試合を除く）。その場で予想を作ることもしない
        var harness = ScheduleScenario.Create();

        (await RevealAsync(harness)).ShouldFailWith(ApplicationErrors.PredictionNotFound);

        harness.Forecasts.Items.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_DataInWrongOrder_FailsAndRecordsNothing()
    {
        // 予想を作る段階の失敗（日程の誤り）は、見せられないにせず、そのまま返す
        var harness = await HarnessWithPredictionAsync();
        ScheduleScenario.AddOutOfOrderPreviousSeason(harness);

        (await RevealAsync(harness)).ShouldFailWith(RatingErrors.OutOfOrder);

        ShouldHaveRecordedNothing(harness);
        harness.Forecasts.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_VerdyNotRegistered_FailsAndRecordsNothing()
    {
        var harness = new Harness(registerVerdy: false);
        ScheduleScenario.Seed(harness);
        harness.Predictions.Items.Add(
            MyPrediction.Create(NextMatch(harness), Harness.Verdy, TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, harness.Clock).ShouldSucceed());

        (await RevealAsync(harness)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);

        ShouldHaveRecordedNothing(harness);
    }

    [Fact]
    public async Task Execute_VerdyNotInMatchOfPrediction_FailsAndRecordsNothing()
    {
        // ヴェルディのチームを取り込み直したなどで、予想を入れた試合と、今のヴェルディのチームが食い違った
        var harness = ScheduleScenario.Create();
        var match = harness.SeedMatch(70, Harness.Kickoff.AddDays(1), Harness.Opponent, Harness.OtherTeam);
        harness.Predictions.Items.Add(
            MyPrediction.Create(match, Harness.Opponent, TeamOutcome.Win, Make.TeamScoreOf(1, 0), null, harness.Clock).ShouldSucceed());

        (await harness.RevealModelForecast().ExecuteAsync(match.Id, Ct)).ShouldFailWith(PredictionErrors.NotVerdyMatch);

        ShouldHaveRecordedNothing(harness);
    }

    [Fact]
    public async Task Execute_VersionOfStoredForecastMissing_ThrowsBeforeRecording()
    {
        // バージョンの行は消さない決まり（4-7）なので、見つからないのはデータかプログラムの誤り
        var harness = await HarnessWithPredictionAsync();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.ModelVersions.Items.Clear();
        harness.ResetSaveCount();

        await Should.ThrowAsync<InvalidOperationException>(() => RevealAsync(harness));

        ShouldHaveRecordedNothing(harness);
    }

    // ---- テスト用の補助 ----

    private static Task<Result<ModelForecastReveal>> RevealAsync(Harness harness) =>
        harness.RevealModelForecast().ExecuteAsync(ScheduleScenario.NextMatchId, Ct);

    private static Match NextMatch(Harness harness) => harness.Matches.Items.Single(m => m.Id == ScheduleScenario.NextMatchId);

    // ID 10 の予想（勝ち 2-1、％なし）を、キックオフの1日前に入れて保存したあとの状態。保存の回数は数え直す
    private static async Task<Harness> HarnessWithPredictionAsync()
    {
        var harness = ScheduleScenario.Create();
        await SavePredictionAsync(harness, ScheduleScenario.NextMatchId, TeamOutcome.Win, 2, 1);
        return harness.ResetSaveCount();
    }

    private static async Task SavePredictionAsync(Harness harness, MatchId matchId, TeamOutcome choice, int verdyGoals, int opponentGoals)
    {
        var command = new SaveMyPredictionCommand(matchId, choice, verdyGoals, opponentGoals, null, null, null);
        (await harness.SaveMyPrediction().ExecuteAsync(command, Ct)).ShouldSucceed();
    }

    private static void ShouldBeUnavailable(Harness harness, ModelForecastReveal reveal, RevealUnavailableReason reason)
    {
        reveal.Forecast.ShouldBeNull();
        reveal.UnavailableReason.ShouldBe(reason);
        ShouldHaveRecordedNothing(harness);
    }

    // 見せた日時も写しも残さず、何も保存していない（見せたことは監査ログにも入れない）
    private static void ShouldHaveRecordedNothing(Harness harness)
    {
        foreach (var prediction in harness.Predictions.Items)
        {
            prediction.ModelRevealedAt.ShouldBeNull();
            prediction.SnapshotAtModelReveal.ShouldBeNull();
        }

        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    // 保存の時点の、自分の予想（見せた記録）と予想の数を残す
    private static StateAtSave WatchSave(Harness harness)
    {
        var state = new StateAtSave();
        harness.Database.OnSaving = () =>
        {
            var prediction = harness.Predictions.Items.Single();
            state.ModelRevealedAt = prediction.ModelRevealedAt;
            state.Snapshot = prediction.SnapshotAtModelReveal;
            state.ForecastCount = harness.Forecasts.Items.Count;
        };
        return state;
    }

    public enum UnfinishedState
    {
        /// <summary>予定のまま、キックオフちょうど</summary>
        AtKickoff,

        /// <summary>予定のまま、キックオフの1時間後（試合中か、まだ取り込んでいない）</summary>
        AfterKickoff,

        /// <summary>キックオフのあとに延期になった</summary>
        PostponedAfterKickoff,

        /// <summary>始まってから中断した（日時はまだ決まっていない）</summary>
        SuspendedAfterKickoff,

        /// <summary>延期のあと、日時を決め直した（また予想を入れられる）</summary>
        RescheduledAfterPostponement,
    }

    private sealed class StateAtSave
    {
        public DateTimeOffset? ModelRevealedAt { get; set; }

        public PredictionSnapshot? Snapshot { get; set; }

        public int ForecastCount { get; set; } = -1;
    }
}
