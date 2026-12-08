using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Reviews;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Tests.Snapshots;

/// <summary>
/// 学習用のスナップショットの書き出し（作業指示書 4-2b）。日程は EvaluationScenario（2025-26 と 2026-27）。
/// 終わった試合は、2025-26 の ID 101〜104（ヴェルディは 101 と 104）と、2026-27 の ID 1、2（ヴェルディは 1）と、テストの中で試合をする ID 10。
/// ID 11（ほかのチーム 対 ヴェルディ）は終わっていない。終わっていない試合のものが、どの表にも入らないことを確かめる（脅威モデルの T11）。
/// </summary>
public class ExportSnapshotTests
{
    private static readonly MatchId _next = ScheduleScenario.NextMatchId;
    private static readonly MatchId _following = ScheduleScenario.FollowingMatchId;

    // 終わったヴェルディの試合（キックオフの順）
    private static readonly int[] _finishedVerdyMatchIds = [101, 104, 1, 10];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_FinishedMatches_ExportsTheMatchesOfAllTeamsInKickoffOrder()
    {
        var harness = await ScenarioAsync();

        var snapshot = await ExportAsync(harness);

        snapshot.Matches.Select(m => m.MatchId.Value).ShouldBe([101, 102, 103, 104, 1, 2, 10]);
        var first = snapshot.Matches[0];
        (first.Season.Value, first.Kickoff, first.HomeTeamId, first.HomeTeamName.Value, first.AwayTeamId, first.AwayTeamName.Value)
            .ShouldBe(("2025-26", new DateTimeOffset(2026, 2, 7, 5, 0, 0, TimeSpan.Zero), Harness.Verdy, "ヴェルディ", Harness.Opponent, "相手のチーム"));
        (first.Score, first.WasSuspended).ShouldBe((Score.Create(1, 0).ShouldSucceed(), false));
        snapshot.Matches.Select(m => m.VerdySide).ShouldBe([Side.Home, null, null, Side.Away, Side.Home, null, Side.Home]);
        snapshot.Matches[^1].Score.ShouldBe(Score.Create(2, 1).ShouldSucceed());
    }

    [Fact]
    public async Task Execute_FinishedVerdyMatch_ExportsTheForecastUsedForTheEvaluation()
    {
        var harness = await ScenarioAsync();

        var snapshot = await ExportAsync(harness);

        // 終わっていない ID 11 の予想は入らない。ID 10 は、2025-26 から Elo を計算しているので、慣らしのシーズンの予想ではない
        var row = snapshot.Forecasts.ShouldHaveSingleItem();
        row.Forecast.ShouldBeSameAs(harness.Forecasts.Items.Single(f => f.MatchId == _next));
        row.IsBurnIn.ShouldBeFalse();
    }

    [Fact]
    public async Task Execute_ForecastMadeAfterKickoff_IsNotExported()
    {
        // 答え合わせと同じく、キックオフより後に作った予想（データの誤りで残ったもの）は使わない
        var harness = await ScenarioAsync();
        var used = harness.Forecasts.Items.Single(f => f.MatchId == _next);
        var kickoff = harness.Matches.Items.Single(m => m.Id == _next).Kickoff.Utc;
        harness.Forecasts.Items.Add(Forecast.Restore(
            used.MatchId, used.ModelVersionName, kickoff.AddMinutes(1), used.DataAsOf, used.HomeRatingBefore, used.AwayRatingBefore,
            used.ExpectedGoals, used.Distribution, used.EloStartSeason).Value);

        var snapshot = await ExportAsync(harness);

        snapshot.Forecasts.ShouldHaveSingleItem().Forecast.ShouldBeSameAs(used);
    }

    [Fact]
    public async Task Execute_ForecastsOfTheFirstEloSeason_AreMarkedAsBurnIn()
    {
        // 2026-27 だけの日程では、Elo の計算を 2026-27 から始めるので、ID 10 の予想は慣らしのシーズンの予想
        var harness = ScheduleScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);

        var snapshot = await ExportAsync(harness);

        snapshot.Forecasts.ShouldHaveSingleItem().IsBurnIn.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_RevealedThenChanged_ExportsTheCopyBeforeTheRevealAndTheFinalPrediction()
    {
        var harness = await ScenarioAsync();
        var prediction = harness.Predictions.Items.Single(p => p.MatchId == _next);

        var snapshot = await ExportAsync(harness);

        snapshot.MyPredictions.Select(p => (p.MatchId, p.Version)).ShouldBe(
            [(_next, MyPredictionVersion.BeforeModelReveal), (_next, MyPredictionVersion.Final)]);
        var before = snapshot.MyPredictions[0];
        var copy = prediction.SnapshotAtModelReveal.ShouldNotBeNull();
        (before.Choice, before.PredictedScore, before.Percentages, before.EvaluationPercentages, before.EvaluationSource, before.UpdatedAt)
            .ShouldBe((TeamOutcome.Win, Make.TeamScoreOf(2, 1), null, copy.EvaluationPercentages, EvaluationPercentagesSource.ConvertedByRuleV1, copy.UpdatedAt));
        var final = snapshot.MyPredictions[1];
        (final.Choice, final.PredictedScore, final.Percentages, final.EvaluationPercentages, final.EvaluationSource, final.UpdatedAt)
            .ShouldBe((TeamOutcome.Draw, Make.TeamScoreOf(1, 1), Make.PercentagesOf(30, 40, 30), Make.PercentagesOf(30, 40, 30), EvaluationPercentagesSource.Entered, prediction.UpdatedAt));
        snapshot.MyPredictions.ShouldAllBe(p => p.EnteredAt == prediction.EnteredAt && p.ModelRevealedAt == prediction.ModelRevealedAt);
        prediction.ModelRevealedAt.ShouldNotBeNull();
        copy.UpdatedAt.ShouldBeLessThan(prediction.UpdatedAt);
    }

    [Fact]
    public async Task Execute_NotRevealed_ExportsTheFinalPredictionAsTheVersionBeforeTheReveal()
    {
        // 答え合わせと同じく、見せていなければ、見る前の版は最後の予想と同じ値
        var harness = EvaluationScenario.Create();
        await EvaluationScenario.PlayNextMatchAsync(harness, 2, 1);
        var prediction = harness.Predictions.Items.Single();

        var snapshot = await ExportAsync(harness);

        snapshot.MyPredictions.Count.ShouldBe(2);
        snapshot.MyPredictions[0].ShouldBe(snapshot.MyPredictions[1] with { Version = MyPredictionVersion.BeforeModelReveal });
        (snapshot.MyPredictions[1].Choice, snapshot.MyPredictions[1].UpdatedAt, snapshot.MyPredictions[1].ModelRevealedAt)
            .ShouldBe((TeamOutcome.Win, prediction.UpdatedAt, null));

        // 書き出しても、モデルの予想を見たことにしない（読んだ予想を変えない）
        (prediction.ModelRevealedAt, prediction.SnapshotAtModelReveal).ShouldBe((null, null));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public async Task Execute_KickoffMovedAroundTheEntry_ExportsOnlyTheVersionsBeforeIt(int kickoffTicksFromEntered, int rows)
    {
        // 答え合わせと同じく、入れた日時が今のキックオフより前の版だけ（脅威モデルの T10）。キックオフが取り込みで、入れた日時のちょうど前後に早まった。
        // 見る前の版（見せたときの写し）の中身にした日時は、入れた日時と同じ。最後の版（見たあとに変えた）は、どの場合も入れない
        var (harness, enteredAt, _) = await RevealedThenChangedAsync();
        MoveKickoffAndFinish(harness, enteredAt.AddTicks(kickoffTicksFromEntered));

        var snapshot = await ExportAsync(harness);

        snapshot.MyPredictions.Count.ShouldBe(rows);
        snapshot.MyPredictions.ShouldAllBe(p => p.Version == MyPredictionVersion.BeforeModelReveal && p.Choice == TeamOutcome.Win);
        snapshot.Matches.ShouldContain(m => m.MatchId == _next);
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public async Task Execute_KickoffMovedAroundTheChange_ExportsTheFinalVersionOnlyIfChangedBeforeIt(int kickoffTicksFromChanged, int rows)
    {
        // 見たあとに変えた日時のちょうど前後にキックオフが早まった。見る前の版は、どの場合も入れる
        var (harness, _, changedAt) = await RevealedThenChangedAsync();
        MoveKickoffAndFinish(harness, changedAt.AddTicks(kickoffTicksFromChanged));

        var snapshot = await ExportAsync(harness);

        snapshot.MyPredictions.Select(p => (p.Version, p.Choice)).ShouldBe(
            new[] { (MyPredictionVersion.BeforeModelReveal, TeamOutcome.Win), (MyPredictionVersion.Final, TeamOutcome.Draw) }.Take(rows));
    }

    [Fact]
    public async Task Execute_Evaluations_ExportsOnlyTheRowsOfFinishedVerdyMatchesInMatchAndSubjectOrder()
    {
        var harness = await ScenarioAsync();
        harness.Evaluations.ListInReverseOrder = true;

        var snapshot = await ExportAsync(harness);

        // 終わっていない ID 11 の行（データの誤りで残ったもの）は入らない
        var expected = _finishedVerdyMatchIds
            .SelectMany(id => harness.Evaluations.Items.Where(e => e.MatchId.Value == id).OrderBy(e => e.Subject))
            .ToList();
        expected.Select(e => e.MatchId.Value).Distinct().ShouldBe(_finishedVerdyMatchIds);
        snapshot.Evaluations.ShouldBe(expected);
        snapshot.Evaluations.ShouldNotContain(e => e.MatchId == _following);
    }

    [Fact]
    public async Task Execute_Review_ExportsPlayersTagsAndStatsWithTheirNamesAndKinds()
    {
        var harness = await ScenarioAsync();
        var review = harness.Reviews.Items.Single(r => r.MatchId == _next);

        var snapshot = await ExportAsync(harness);

        snapshot.PlayerReviews.Select(p => (p.MatchId, p.PlayerId.Value, p.PlayerName.Value, p.Position)).ShouldBe(
            [(_next, 1, "選手1", Position.Forward), (_next, 2, "選手2", Position.Defender)]);
        var scorer = snapshot.PlayerReviews[0];
        (scorer.Appearance.Minutes, scorer.Appearance.Goals).ShouldBe((90, 1));
        scorer.Rating.ShouldNotBeNull().Final.ShouldBe(Make.RatingOf(7.5m));
        scorer.Rating.ShouldBe(review.Ratings.Single(r => r.PlayerId.Value == 1));
        scorer.Mvp.ShouldBe(new MvpSelection(new PlayerId(1), IsManual: true));
        var defender = snapshot.PlayerReviews[1];
        (defender.Appearance.Minutes, defender.Appearance.YellowCards, defender.Mvp).ShouldBe((60, 1, null));
        defender.Rating.ShouldBe(review.Ratings.SingleOrDefault(r => r.PlayerId.Value == 2));
        defender.Rating?.Final.ShouldBeNull();

        snapshot.ReviewTags.ShouldBe(
        [
            new SnapshotReviewTag(_next, new TagId(1), Make.NameOf("前からの守備"), TagKind.Good, TagSource.Manual),
            new SnapshotReviewTag(_next, new TagId(2), Make.NameOf("セットプレーの失点"), TagKind.Bad, TagSource.Suggested),
        ]);

        snapshot.TeamStats.ShouldBe(
        [
            new SnapshotTeamStats(_next, IsVerdy: true, review.Stats.ShouldNotBeNull().Verdy),
            new SnapshotTeamStats(_next, IsVerdy: false, review.Stats.Opponent),
        ]);
        snapshot.TeamStats[0].Stats.DistanceKm.ShouldBe(110.5m);
        snapshot.TeamStats[1].Stats.Shots.ShouldBe(8);
    }

    [Fact]
    public async Task Execute_ReviewWithoutStats_ExportsNoStatsRows()
    {
        var harness = await ScenarioAsync();
        (await harness.SaveMatchReview().ExecuteAsync(ReviewCommand() with { Stats = null }, Ct)).ShouldSucceed();

        var snapshot = await ExportAsync(harness);

        snapshot.TeamStats.ShouldBeEmpty();
        snapshot.PlayerReviews.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Execute_ReadsForecastsPredictionsAndReviewsOnlyOfFinishedVerdyMatches()
    {
        var harness = await ScenarioAsync();
        harness.Forecasts.ListByMatchRequests.Clear();
        harness.Predictions.ListByMatchesRequests.Clear();
        harness.Reviews.ListByMatchesRequests.Clear();
        var findCalls = (harness.Predictions.FindByMatchCalls, harness.Reviews.FindByMatchCalls);

        var snapshot = await ExportAsync(harness);

        // 終わっていない ID 11 のモデルの予想、自分の予想、レビューは、読みもしない（1試合ずつも読まない）
        harness.Forecasts.ListByMatchRequests.Select(id => id.Value).ShouldBe(_finishedVerdyMatchIds);
        harness.Predictions.ListByMatchesRequests.ShouldHaveSingleItem().Select(id => id.Value).ShouldBe(_finishedVerdyMatchIds);
        harness.Reviews.ListByMatchesRequests.ShouldHaveSingleItem().Select(id => id.Value).ShouldBe(_finishedVerdyMatchIds);
        (harness.Predictions.FindByMatchCalls, harness.Reviews.FindByMatchCalls).ShouldBe(findCalls);
        snapshot.MyPredictions.ShouldNotContain(p => p.MatchId == _following);
        snapshot.ReviewTags.ShouldNotContain(t => t.MatchId == _following);
    }

    [Fact]
    public async Task Execute_SavesOnlyThroughTheSnapshotStoreAndChangesNothing()
    {
        var harness = await ScenarioAsync();
        var prediction = harness.Predictions.Items.Single(p => p.MatchId == _next);
        var predictionBefore = (prediction.Choice, prediction.UpdatedAt, prediction.ModelRevealedAt, prediction.SnapshotAtModelReveal);
        var review = harness.Reviews.Items.Single(r => r.MatchId == _next);
        var reviewBefore = (
            Appearances: review.Appearances.ToList(),
            Ratings: review.Ratings.ToList(),
            review.Mvp,
            Tags: review.Tags.ToList(),
            review.Memo,
            review.Stats);

        var record = (await harness.ExportSnapshot().ExecuteAsync(Ct)).ShouldSucceed();

        var snapshot = harness.Snapshots.Saved.ShouldHaveSingleItem();
        record.CreatedAt.ShouldBe(harness.Clock.GetUtcNow());
        snapshot.CreatedAt.ShouldBe(harness.Clock.GetUtcNow());
        record.Name.ShouldBe("fake-1");
        (harness.Database.SaveCount, harness.Database.UnsavedChanges).ShouldBe((0, 0));

        // 読んだ予想とレビューを変えない
        (prediction.Choice, prediction.UpdatedAt, prediction.ModelRevealedAt, prediction.SnapshotAtModelReveal).ShouldBe(predictionBefore);
        review.Appearances.ShouldBe(reviewBefore.Appearances);
        review.Ratings.ShouldBe(reviewBefore.Ratings);
        review.Mvp.ShouldBe(reviewBefore.Mvp);
        review.Tags.ShouldBe(reviewBefore.Tags);
        review.Memo.ShouldBe(reviewBefore.Memo);
        review.Stats.ShouldBe(reviewBefore.Stats);
    }

    [Fact]
    public async Task Execute_NoMatches_FailsWithoutSaving()
    {
        var harness = new Harness();

        (await harness.ExportSnapshot().ExecuteAsync(Ct)).ShouldFailWith(ApplicationErrors.NothingToExport);

        harness.Snapshots.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_NoFinishedMatches_FailsWithoutSaving()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        (await harness.ExportSnapshot().ExecuteAsync(Ct)).ShouldFailWith(ApplicationErrors.NothingToExport);

        harness.Snapshots.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_VerdyNotRegistered_FailsWithoutSaving()
    {
        var harness = new Harness(registerVerdy: false);
        harness.SeedFinishedMatch(1, 0, Harness.Opponent, Harness.OtherTeam);

        (await harness.ExportSnapshot().ExecuteAsync(Ct)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);

        harness.Snapshots.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_OnlyOtherTeamsMatchesFinished_ExportsTheMatchesAndEmptyVerdyTables()
    {
        var harness = new Harness();
        harness.SeedFinishedMatch(1, 0, Harness.Opponent, Harness.OtherTeam);

        var snapshot = await ExportAsync(harness);

        snapshot.Matches.ShouldHaveSingleItem().VerdySide.ShouldBeNull();
        (snapshot.Forecasts.Count, snapshot.MyPredictions.Count, snapshot.Evaluations.Count).ShouldBe((0, 0, 0));
        (snapshot.PlayerReviews.Count, snapshot.ReviewTags.Count, snapshot.TeamStats.Count).ShouldBe((0, 0, 0));
    }

    [Fact]
    public async Task Execute_ReviewedPlayerNotInTheRoster_Throws()
    {
        // 名簿の選手は消さないので、データかプログラムの誤り
        var harness = await ScenarioAsync();
        harness.Players.Items.RemoveAll(p => p.Id.Value == 2);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.ExportSnapshot().ExecuteAsync(Ct));

        harness.Snapshots.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_MatchTeamNotInTheTeamList_Throws()
    {
        // チームは消さないので、データかプログラムの誤り（ヴェルディの試合でない、終わった試合のチーム）
        var harness = await ScenarioAsync();
        harness.Teams.Items.RemoveAll(t => t.Id == Harness.OtherTeam);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.ExportSnapshot().ExecuteAsync(Ct));

        harness.Snapshots.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_ReviewedTagNotInTheMaster_Throws()
    {
        var harness = await ScenarioAsync();
        harness.Tags.Items.RemoveAll(t => t.Id.Value == 2);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.ExportSnapshot().ExecuteAsync(Ct));

        harness.Snapshots.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_Cancelled_Throws()
    {
        var harness = await ScenarioAsync();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => harness.ExportSnapshot().ExecuteAsync(cancellation.Token));

        harness.Snapshots.Saved.ShouldBeEmpty();
    }

    private static async Task<Snapshot> ExportAsync(Harness harness)
    {
        (await harness.ExportSnapshot().ExecuteAsync(Ct)).ShouldSucceed();
        return harness.Snapshots.Saved.ShouldHaveSingleItem();
    }

    // ID 10 を、勝ち 2-1 を入れ、モデルの予想を見てから、引き分け 1-1（％あり）に変えて、2-1 で終える。答え合わせとレビューをする。
    // ID 11（終わっていない）には、モデルの予想と自分の予想と、（データの誤りで）レビューと答え合わせの行を入れる
    private static async Task<Harness> ScenarioAsync()
    {
        var harness = EvaluationScenario.Create();
        harness.Players.Items.Add(Make.PlayerOf(1, Position.Forward));
        harness.Players.Items.Add(Make.PlayerOf(2, Position.Defender));
        harness.Tags.Items.Add(Make.TagOf(1, "前からの守備", TagKind.Good));
        harness.Tags.Items.Add(Make.TagOf(2, "セットプレーの失点", TagKind.Bad));

        (await harness.SaveMyPrediction().ExecuteAsync(new SaveMyPredictionCommand(_next, TeamOutcome.Win, 2, 1, null, null, null), Ct)).ShouldSucceed();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull().MatchId.ShouldBe(_next);
        harness.Clock.Advance(TimeSpan.FromHours(1));
        (await harness.RevealModelForecast().ExecuteAsync(_next, Ct)).ShouldSucceed();
        harness.Clock.Advance(TimeSpan.FromHours(1));
        (await harness.SaveMyPrediction().ExecuteAsync(new SaveMyPredictionCommand(_next, TeamOutcome.Draw, 1, 1, 30, 40, 30), Ct)).ShouldSucceed();
        EvaluationScenario.FinishNextMatch(harness, 2, 1);
        (await harness.EvaluateMatches().ExecuteAsync(Ct)).ShouldSucceed();
        (await harness.SaveMatchReview().ExecuteAsync(ReviewCommand(), Ct)).ShouldSucceed();

        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed().Forecast.ShouldNotBeNull().MatchId.ShouldBe(_following);
        (await harness.SaveMyPrediction().ExecuteAsync(new SaveMyPredictionCommand(_following, TeamOutcome.Loss, 0, 1, null, null, null), Ct)).ShouldSucceed();
        var unfinishedReview = MatchReview.Start(_following);
        unfinishedReview.AddTag(new TagId(1), TagSource.Manual);
        harness.Reviews.Items.Add(unfinishedReview);
        harness.Evaluations.Items.Add(harness.Evaluations.Items.First(e => e.MatchId == _next) with { MatchId = _following });

        harness.ResetSaveCount();
        return harness;
    }

    // ID 10 に、勝ち 2-1 を入れ、1時間後にモデルの予想を見て、さらに1時間後に引き分け 1-1 に変える（試合はまだ終えない）。入れた日時と変えた日時を返す
    private static async Task<(Harness Harness, DateTimeOffset EnteredAt, DateTimeOffset ChangedAt)> RevealedThenChangedAsync()
    {
        var harness = EvaluationScenario.Create();
        (await harness.SaveMyPrediction().ExecuteAsync(new SaveMyPredictionCommand(_next, TeamOutcome.Win, 2, 1, null, null, null), Ct)).ShouldSucceed();
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.Clock.Advance(TimeSpan.FromHours(1));
        (await harness.RevealModelForecast().ExecuteAsync(_next, Ct)).ShouldSucceed();
        harness.Clock.Advance(TimeSpan.FromHours(1));
        (await harness.SaveMyPrediction().ExecuteAsync(new SaveMyPredictionCommand(_next, TeamOutcome.Draw, 1, 1, null, null, null), Ct)).ShouldSucceed();
        var prediction = harness.Predictions.Items.Single(p => p.MatchId == _next);
        prediction.SnapshotAtModelReveal.ShouldNotBeNull().UpdatedAt.ShouldBe(prediction.EnteredAt);
        prediction.UpdatedAt.ShouldBe(prediction.EnteredAt.AddHours(2));
        return (harness, prediction.EnteredAt, prediction.UpdatedAt);
    }

    // キックオフを決め直して（取り込みで早まった）、試合を 2-1 で終える
    private static void MoveKickoffAndFinish(Harness harness, DateTimeOffset kickoff)
    {
        EvaluationScenario.NextMatch(harness).Reschedule(KickoffTime.From(kickoff)).ShouldSucceed();
        EvaluationScenario.FinishNextMatch(harness, 2, 1);
    }

    private static SaveMatchReviewCommand ReviewCommand() =>
        new(
            _next,
            [Make.AppearanceOf(2, minutes: 60, yellowCards: 1), Make.AppearanceOf(1, minutes: 90, goals: 1)],
            [Make.FinalOf(1, 7.5m)],
            new PlayerId(1),
            [new ReviewTagInput(new TagId(2), TagSource.Suggested), new ReviewTagInput(new TagId(1), TagSource.Manual)],
            "書き出さないメモ",
            new MatchStatsInput(Make.TeamStatsOf(55, 12, 5, 6, 110.5m, 150), Make.TeamStatsOf(45, 8, 3, 2, 108.25m, 140)));
}
