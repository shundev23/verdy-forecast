using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Reviews;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Tests.Reviews;

/// <summary>
/// 試合: ヴェルディのホームで 2-1 の勝ち（指定しないとき）。
/// 名簿: 選手1は DF、選手2は FW、選手3は MF（背番号は ID と同じ）。
/// タグ: 1「前線からのプレス」（良い）、2「セットプレーの失点」（悪い）、3「古いタグ」（良い、使用中でない）。
/// 参考点（作業指示書 D6 のルール v1）: 2-1 の勝ちで、90分出た DF は 6.0＋0.5（勝ち）＝6.5、2得点の FW は 6.0＋2.0＋0.5＝8.5。
/// </summary>
public class SaveMatchReviewTests
{
    private static readonly PlayerId _player1 = new(1);
    private static readonly PlayerId _player2 = new(2);
    private static readonly PlayerId _player3 = new(3);
    private static readonly TagId _pressing = new(1);
    private static readonly TagId _setPieceGoal = new(2);
    private static readonly TagId _oldTag = new(3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- 新しいレビュー ----

    [Fact]
    public async Task Execute_NewReview_SavesEverythingWithReferenceScoresAndAutomaticMvp()
    {
        var harness = HarnessWithFinishedMatch();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand(), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Created);
        var review = harness.Reviews.Items.ShouldHaveSingleItem();
        review.MatchId.ShouldBe(Harness.MatchId);
        review.Appearances.Select(a => a.PlayerId).ShouldBe([_player1, _player2]);
        review.Ratings.OrderBy(r => r.PlayerId.Value).ShouldBe([
            new PlayerRating(_player1, Make.RatingOf(6.5m), Make.RatingOf(6.0m)),
            new PlayerRating(_player2, Make.RatingOf(8.5m), Make.RatingOf(8.0m)),
        ]);
        review.Mvp.ShouldBe(new MvpSelection(_player2, IsManual: false));
        review.Tags.ShouldBe([new ReviewTag(_pressing, TagSource.Suggested), new ReviewTag(_setPieceGoal, TagSource.Manual)]);
        review.Memo.ShouldBe("前からのプレスがはまった。");
        review.Stats.ShouldNotBeNull();
        review.Stats.Verdy.PossessionPercent.ShouldBe(55);
        review.Stats.Opponent.Shots.ShouldBe(8);
        harness.AuditLog.Entries.ShouldHaveSingleItem().ShouldBe(
            harness.Clock.GetUtcNow(),
            AuditTarget.MatchReview,
            Harness.MatchId,
            AuditAction.Created,
            AuditItem.Appearances,
            AuditItem.Ratings,
            AuditItem.Mvp,
            AuditItem.Tags,
            AuditItem.Memo,
            AuditItem.Stats);
        ShouldBeSavedOnce(harness);
    }

    [Fact]
    public async Task Execute_NewReviewWithOnlyMemo_AuditsOnlyMemo()
    {
        var harness = HarnessWithFinishedMatch();

        var result = await harness.SaveMatchReview().ExecuteAsync(Command(memo: "メモだけ。"), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Created);
        harness.Reviews.Items.ShouldHaveSingleItem().Memo.ShouldBe("メモだけ。");
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Memo]);
    }

    [Fact]
    public async Task Execute_NewReviewWithNothing_ReturnsUnchangedAndAddsNothing()
    {
        var harness = HarnessWithFinishedMatch();

        var result = await harness.SaveMatchReview().ExecuteAsync(Command(), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        harness.Reviews.Items.ShouldBeEmpty();
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NewReviewWithAllEmptyStats_ReturnsUnchangedAndAddsNothing()
    {
        // どの項目も空のスタッツは、入れていないのと同じ
        var harness = HarnessWithFinishedMatch();

        var result = await harness.SaveMatchReview().ExecuteAsync(Command(stats: new MatchStatsInput(Make.TeamStatsOf(), Make.TeamStatsOf())), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        harness.Reviews.Items.ShouldBeEmpty();
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_VerdyIsAwayTeam_CalculatesReferenceScoresFromVerdysSide()
    {
        // アウェイで 3-0 の勝ち（ホームから見て 0-3）。90分出た DF は 6.0＋0.5（勝ち）＋0.5（無失点）＝7.0
        var harness = HarnessWithFinishedMatch(homeGoals: 0, awayGoals: 3, home: Harness.Opponent, away: Harness.Verdy);

        var result = await harness.SaveMatchReview().ExecuteAsync(Command(appearances: [Make.AppearanceOf(1)]), Ct);

        result.ShouldSucceed();
        harness.Reviews.Items.Single().Ratings.ShouldHaveSingleItem().ShouldBe(new PlayerRating(_player1, Make.RatingOf(7.0m), Final: null));
    }

    [Fact]
    public async Task Execute_InactivePlayer_CanBeRecorded()
    {
        // 退団した選手（在籍中でない）も、過去の試合の出場の記録に入れられる（名簿から消さないのは、このため。画面 S3 の選択肢も同じ。3-2d）
        var harness = HarnessWithFinishedMatch();
        harness.Players.Items.Single(p => p.Id == _player3).Deactivate();

        var result = await harness.SaveMatchReview().ExecuteAsync(Command(appearances: [Make.AppearanceOf(3)], finals: [Make.FinalOf(3, 6.5m)]), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Created);
        harness.Reviews.Items.Single().Ratings.ShouldHaveSingleItem().ShouldBe(new PlayerRating(_player3, Make.RatingOf(6.5m), Make.RatingOf(6.5m)));
    }

    [Fact]
    public async Task Execute_PlayerUnder15Minutes_HasNoReferenceScoreButCanBeRated()
    {
        var harness = HarnessWithFinishedMatch();

        var result = await harness.SaveMatchReview().ExecuteAsync(
            Command(appearances: [Make.AppearanceOf(3, minutes: 14)], finals: [Make.FinalOf(3, 6.0m)]),
            Ct);

        result.ShouldSucceed();
        harness.Reviews.Items.Single().Ratings.ShouldHaveSingleItem().ShouldBe(new PlayerRating(_player3, Reference: null, Make.RatingOf(6.0m)));
    }

    // ---- 保存してあるレビューを変える ----

    [Fact]
    public async Task Execute_SameContentAgain_ReturnsUnchangedWithoutAuditOrSave()
    {
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand(), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_SameContentInDifferentOrder_ReturnsUnchanged()
    {
        var harness = await HarnessWithSavedReview();
        var command = FullCommand() with
        {
            Appearances = [.. FullCommand().Appearances.Reverse()],
            FinalRatings = [.. FullCommand().FinalRatings.Reverse()],
            Tags = [.. FullCommand().Tags.Reverse()],
        };

        var result = await harness.SaveMatchReview().ExecuteAsync(command, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
    }

    [Fact]
    public async Task Execute_ChangedCommand_ChangesAppearancesRatingsTagsAndMemo()
    {
        // 下の「確かめて、失敗にする」テストで、誤りと一緒に送る変更。これだけなら保存できることを確かめておく
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(ChangedCommand(), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        var review = harness.Reviews.Items.Single();
        review.Memo.ShouldBe("変えたメモ。");
        review.Tags.ShouldBe([new ReviewTag(_pressing, TagSource.Suggested)]);
        review.Ratings.Single(r => r.PlayerId == _player2).Reference.ShouldBe(Make.RatingOf(7.5m));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems
            .ShouldBe([AuditItem.Appearances, AuditItem.Ratings, AuditItem.Tags, AuditItem.Memo]);
        ShouldBeSavedOnce(harness);
    }

    [Fact]
    public async Task Execute_RemoveAppearance_RemovesItsRatingAndRecalculatesMvp()
    {
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(
            FullCommand() with { Appearances = [Make.AppearanceOf(1)], FinalRatings = [Make.FinalOf(1, 6.0m)] },
            Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        var review = harness.Reviews.Items.Single();
        review.Appearances.ShouldHaveSingleItem().PlayerId.ShouldBe(_player1);
        review.Ratings.ShouldHaveSingleItem().PlayerId.ShouldBe(_player1);
        review.Mvp.ShouldBe(new MvpSelection(_player1, IsManual: false));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ShouldBe(
            harness.Clock.GetUtcNow(), AuditTarget.MatchReview, Harness.MatchId, AuditAction.Changed, AuditItem.Appearances, AuditItem.Ratings, AuditItem.Mvp);
        ShouldBeSavedOnce(harness);
    }

    [Fact]
    public async Task Execute_ChangeAppearance_RecalculatesReferenceScore()
    {
        // FW の得点を 2 から 1 に直すと、参考点は 8.5 から 7.5 になる
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(
            FullCommand() with { Appearances = [Make.AppearanceOf(1), Make.AppearanceOf(2, goals: 1)] },
            Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Ratings.Single(r => r.PlayerId == _player2).Reference.ShouldBe(Make.RatingOf(7.5m));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Appearances, AuditItem.Ratings]);
    }

    [Fact]
    public async Task Execute_RemoveFinal_KeepsReferenceAndRecalculatesMvp()
    {
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { FinalRatings = [Make.FinalOf(1, 6.0m)] }, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        var review = harness.Reviews.Items.Single();
        review.Ratings.Single(r => r.PlayerId == _player2).ShouldBe(new PlayerRating(_player2, Make.RatingOf(8.5m), Final: null));
        review.Mvp.ShouldBe(new MvpSelection(_player1, IsManual: false));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Ratings, AuditItem.Mvp]);
    }

    [Fact]
    public async Task Execute_RemoveFinalOfPlayerWithoutReference_RemovesRating()
    {
        var harness = HarnessWithFinishedMatch();
        (await harness.SaveMatchReview().ExecuteAsync(
            Command(appearances: [Make.AppearanceOf(3, minutes: 10)], finals: [Make.FinalOf(3, 6.0m)]),
            Ct)).ShouldSucceed();

        var result = await harness.SaveMatchReview().ExecuteAsync(Command(appearances: [Make.AppearanceOf(3, minutes: 10)]), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Ratings.ShouldBeEmpty();
    }

    [Fact]
    public async Task Execute_ManualMvp_IsKept()
    {
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { ManualMvp = _player1 }, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Mvp.ShouldBe(new MvpSelection(_player1, IsManual: true));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Mvp]);
    }

    [Fact]
    public async Task Execute_ManualMvpThenNone_ReturnsToAutomaticMvp()
    {
        var harness = await HarnessWithSavedReview();
        (await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { ManualMvp = _player1 }, Ct)).ShouldSucceed();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand(), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Mvp.ShouldBe(new MvpSelection(_player2, IsManual: false));
    }

    [Fact]
    public async Task Execute_ChangeMemo_AuditsOnlyMemo()
    {
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { Memo = "後半は押し込まれた。" }, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Memo.ShouldBe("後半は押し込まれた。");
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Memo]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Execute_RemoveMemo_AuditsOnlyMemo(string? memo)
    {
        // メモは、null か空なら、保存してあるメモを消す
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { Memo = memo }, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Memo.ShouldBe(string.Empty);
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Memo]);
    }

    [Fact]
    public async Task Execute_MemoWithSurroundingWhiteSpace_IsSavedAsWritten()
    {
        // メモは、前後の空白や改行も、書いたとおりに残す（作業指示書 D10）
        var harness = await HarnessWithSavedReview();
        var memo = "  後半は押し込まれた。\r\n";

        (await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { Memo = memo }, Ct)).ShouldSucceed().ShouldBe(SaveKind.Changed);

        harness.Reviews.Items.Single().Memo.ShouldBe(memo);
    }

    [Fact]
    public async Task Execute_RemoveStats_AuditsOnlyStats()
    {
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { Stats = null }, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Stats.ShouldBeNull();
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Stats]);
    }

    [Fact]
    public async Task Execute_AllEmptyStatsForSavedStats_RemovesStats()
    {
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(
            FullCommand() with { Stats = new MatchStatsInput(Make.TeamStatsOf(), Make.TeamStatsOf()) },
            Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Stats.ShouldBeNull();
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Stats]);
    }

    [Fact]
    public async Task Execute_ChangeTags_AuditsOnlyTags()
    {
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(
            FullCommand() with { Tags = [new ReviewTagInput(_setPieceGoal, TagSource.Manual)] },
            Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Tags.ShouldBe([new ReviewTag(_setPieceGoal, TagSource.Manual)]);
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Tags]);
    }

    [Fact]
    public async Task Execute_ExistingTagWithDifferentSource_KeepsFirstSource()
    {
        // 付いているタグの選び方は、最初に付けたときのまま（AI の候補から選んだことを残す）
        var harness = await HarnessWithSavedReview();

        var result = await harness.SaveMatchReview().ExecuteAsync(
            FullCommand() with { Tags = [new ReviewTagInput(_pressing, TagSource.Manual), new ReviewTagInput(_setPieceGoal, TagSource.Manual)] },
            Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        harness.Reviews.Items.Single().Tags.ShouldContain(new ReviewTag(_pressing, TagSource.Suggested));
    }

    [Fact]
    public async Task Execute_InactiveTagAlreadyOnReview_CanBeKept()
    {
        var harness = await HarnessWithSavedReview();
        harness.Tags.Items.Single(t => t.Id == _pressing).Deactivate();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { Memo = "メモを直した。" }, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Tags.ShouldContain(new ReviewTag(_pressing, TagSource.Suggested));
    }

    // ---- 保存のたびに、参考点と自動の MVP を計算し直す（作業指示書 D6 の 3-2 で決めた点） ----

    [Fact]
    public async Task Execute_MatchScoreCorrectedThenSameContent_RecalculatesReferenceScores()
    {
        // 取得元の訂正で 2-1 が 2-0 になると、90分出た DF は無失点の加点で 6.5 から 7.0 になる
        var harness = await HarnessWithSavedReview();
        harness.Matches.Items.Single().RecordResult(Score.Create(2, 0).ShouldSucceed()).ShouldSucceed();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand(), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Ratings.Single(r => r.PlayerId == _player1).Reference.ShouldBe(Make.RatingOf(7.0m));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Ratings]);
    }

    [Fact]
    public async Task Execute_ScoreCorrectedBelowRecordedCounts_MemoChangeIsSaved()
    {
        // 出場の記録の数は、試合のスコアと照らし合わせない（作業指示書の「3-3 の方針で決めたこと」）。
        // スコアがあとで 1-0 に訂正されて、記録の得点・アシスト・オウンゴールを下回っても、メモだけの直しは保存できる
        var harness = HarnessWithFinishedMatch();
        var command = Command(
            appearances: [Make.AppearanceOf(1, ownGoals: 1), Make.AppearanceOf(2, goals: 2, assists: 2)],
            memo: "試合の直後のメモ。");
        (await harness.SaveMatchReview().ExecuteAsync(command, Ct)).ShouldSucceed();
        harness.Matches.Items.Single().RecordResult(Score.Create(1, 0).ShouldSucceed()).ShouldSucceed();
        harness.ResetSaveCount();

        var result = await harness.SaveMatchReview().ExecuteAsync(command with { Memo = "見直したあとのメモ。" }, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Memo.ShouldBe("見直したあとのメモ。");
    }

    [Fact]
    public async Task Execute_PositionChangedThenSameContent_RecalculatesReferenceScores()
    {
        // 2-0 の勝ちで90分出た選手1は、DF なら無失点の加点で 7.0、MF なら 6.5
        var harness = HarnessWithFinishedMatch(homeGoals: 2, awayGoals: 0);
        var command = Command(appearances: [Make.AppearanceOf(1)]);
        (await harness.SaveMatchReview().ExecuteAsync(command, Ct)).ShouldSucceed();
        var player1 = harness.Players.Items.Single(p => p.Id == _player1);
        player1.Update(player1.Name, player1.ShirtNumber, Position.Midfielder);
        harness.ResetSaveCount();

        var result = await harness.SaveMatchReview().ExecuteAsync(command, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Ratings.ShouldHaveSingleItem().Reference.ShouldBe(Make.RatingOf(6.5m));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Ratings]);
    }

    [Fact]
    public async Task Execute_ShirtNumberChangedThenSameContent_RecalculatesAutomaticMvp()
    {
        // 選手1と選手3は、最終点、得点、アシスト、出場時間が同じなので、背番号の小さいほうが MVP になる（作業指示書 D7）
        var harness = HarnessWithFinishedMatch();
        var command = Command(
            appearances: [Make.AppearanceOf(1), Make.AppearanceOf(3)],
            finals: [Make.FinalOf(1, 7.0m), Make.FinalOf(3, 7.0m)]);
        (await harness.SaveMatchReview().ExecuteAsync(command, Ct)).ShouldSucceed();
        harness.Reviews.Items.Single().Mvp.ShouldBe(new MvpSelection(_player1, IsManual: false));
        var player1 = harness.Players.Items.Single(p => p.Id == _player1);
        player1.Update(player1.Name, ShirtNumber.Create(30).ShouldSucceed(), player1.Position);
        harness.ResetSaveCount();

        var result = await harness.SaveMatchReview().ExecuteAsync(command, Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Changed);
        harness.Reviews.Items.Single().Mvp.ShouldBe(new MvpSelection(_player3, IsManual: false));
        harness.AuditLog.Entries.ShouldHaveSingleItem().ChangedItems.ShouldBe([AuditItem.Mvp]);
    }

    // ---- 試合とチームの確認（レビューを読む前に失敗にする） ----

    [Fact]
    public async Task Execute_UnknownMatch_FailsWithMatchNotFound()
    {
        var harness = HarnessWithFinishedMatch();

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { MatchId = new MatchId(Harness.MatchId.Value + 1) }, Ct);

        result.ShouldFailWith(ApplicationErrors.MatchNotFound);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_VerdyNotRegistered_FailsWithVerdyNotRegistered()
    {
        var harness = new Harness(registerVerdy: false);
        harness.SeedFinishedMatch(2, 1);

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand(), Ct);

        result.ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_MatchWithoutVerdy_FailsWithNotVerdyMatch()
    {
        var harness = HarnessWithFinishedMatch(home: Harness.Opponent, away: Harness.OtherTeam);

        var result = await harness.SaveMatchReview().ExecuteAsync(FullCommand(), Ct);

        result.ShouldFailWith(ReviewErrors.NotVerdyMatch);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_MatchNotFinished_FailsWithMatchNotFinished()
    {
        var harness = new Harness();
        harness.SeedScheduledMatch();

        var result = await harness.SaveMatchReview().ExecuteAsync(Command(memo: "まだ試合前。"), Ct);

        result.ShouldFailWith(ReviewErrors.MatchNotFinished);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_NullCommand_Throws()
    {
        var harness = HarnessWithFinishedMatch();

        (await Should.ThrowAsync<ArgumentNullException>(() => harness.SaveMatchReview().ExecuteAsync(null!, Ct))).ParamName.ShouldBe("command");
    }

    // ---- 入力を確かめて、失敗にする ----
    // 入力をすべて確かめてからレビューを変えるので、正しい変更（ChangedCommand）と一緒に送っても、保存してあるレビューは何も変わらない

    [Fact]
    public Task Execute_InvalidAppearance_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        // 誤りの前に、変わる記録（FW の得点）を置く（1人ずつ入れながら確かめるような作りにすると、ここで見つかる）
        ChangedCommand() with { Appearances = [Make.AppearanceOf(1), Make.AppearanceOf(2, goals: 1), Make.AppearanceOf(3, minutes: 0)] },
        ReviewErrors.MinutesOutOfRange);

    [Fact]
    public Task Execute_DuplicateAppearance_FailsWithDuplicatePlayerAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Appearances = [Make.AppearanceOf(1), Make.AppearanceOf(2), Make.AppearanceOf(1, minutes: 45)] },
        ApplicationErrors.DuplicatePlayer);

    [Fact]
    public Task Execute_PlayerNotInRoster_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Appearances = [Make.AppearanceOf(1), Make.AppearanceOf(2), Make.AppearanceOf(99)] },
        ReviewErrors.PlayerNotInRoster);

    [Fact]
    public Task Execute_FinalForPlayerWhoDidNotAppear_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { FinalRatings = [Make.FinalOf(1, 6.5m), Make.FinalOf(3, 6.0m)] },
        ReviewErrors.PlayerNotAppeared);

    [Fact]
    public Task Execute_FinalNotInSteps_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { FinalRatings = [Make.FinalOf(1, 6.3m)] },
        ReviewErrors.RatingInvalidStep);

    [Fact]
    public Task Execute_DuplicateFinal_FailsWithDuplicatePlayerAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { FinalRatings = [Make.FinalOf(1, 6.0m), Make.FinalOf(1, 7.0m)] },
        ApplicationErrors.DuplicatePlayer);

    [Fact]
    public Task Execute_ManualMvpWhoDidNotAppear_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { ManualMvp = _player3 },
        ReviewErrors.PlayerNotAppeared);

    [Fact]
    public Task Execute_DuplicateTag_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Tags = [new ReviewTagInput(_pressing, TagSource.Suggested), new ReviewTagInput(_pressing, TagSource.Manual)] },
        ApplicationErrors.DuplicateTag);

    [Fact]
    public Task Execute_UnknownTag_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Tags = [new ReviewTagInput(new TagId(99), TagSource.Manual)] },
        ApplicationErrors.TagNotInMaster);

    [Fact]
    public Task Execute_InactiveTagNotOnReview_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Tags = [new ReviewTagInput(_pressing, TagSource.Suggested), new ReviewTagInput(_oldTag, TagSource.Manual)] },
        ApplicationErrors.TagInactive);

    [Fact]
    public Task Execute_ShotsOnTargetOverShots_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Stats = new MatchStatsInput(Make.TeamStatsOf(shots: 3, shotsOnTarget: 4), Make.TeamStatsOf()) },
        ReviewErrors.ShotsOnTargetExceedShots);

    [Fact]
    public Task Execute_InvalidOpponentStats_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Stats = new MatchStatsInput(Make.TeamStatsOf(), Make.TeamStatsOf(cornerKicks: -1)) },
        ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public Task Execute_StatsOverLimit_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Stats = new MatchStatsInput(Make.TeamStatsOf(sprints: 1000), Make.TeamStatsOf()) },
        ReviewErrors.StatsValueOutOfRange);

    [Fact]
    public Task Execute_AppearanceCountOverLimit_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Appearances = [Make.AppearanceOf(1), Make.AppearanceOf(2, goals: 11)] },
        ReviewErrors.CountOutOfRange);

    [Fact]
    public Task Execute_TooLongMemo_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        // メモは2,000文字まで（作業指示書 D10）
        ChangedCommand() with { Memo = new string('あ', 2001) },
        ReviewErrors.MemoTooLong);

    [Fact]
    public async Task Execute_MemoAtMaxLength_IsSaved()
    {
        var harness = await HarnessWithSavedReview();
        var memo = new string('あ', 2000);

        (await harness.SaveMatchReview().ExecuteAsync(FullCommand() with { Memo = memo }, Ct)).ShouldSucceed().ShouldBe(SaveKind.Changed);

        harness.Reviews.Items.Single().Memo.ShouldBe(memo);
        ShouldBeSavedOnce(harness);
    }

    // ---- 入力の形（作業指示書 3-3）。一覧、入れ子の入力、一覧の要素の null は、何かを読む前に input.invalid にする ----
    // （API の入口の JSON の設定では、一覧の要素の null を断れないため）

    [Theory]
    [InlineData("出場の記録の一覧")]
    [InlineData("出場の記録の要素")]
    [InlineData("最終点の一覧")]
    [InlineData("最終点の要素")]
    [InlineData("タグの一覧")]
    [InlineData("タグの要素")]
    [InlineData("ヴェルディのスタッツ")]
    [InlineData("相手のスタッツ")]
    public async Task Execute_NullInInput_FailsWithInvalidInputBeforeReadingAnything(string nullPart)
    {
        // 試合も登録していないので、読んでいれば match.notFound になる
        var harness = new Harness();

        (await harness.SaveMatchReview().ExecuteAsync(CommandWithNull(nullPart), Ct)).ShouldFailWith(ApplicationErrors.InvalidInput);

        harness.Matches.ReadCalls.ShouldBe(0);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public Task Execute_NullAppearance_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        CommandWithNull("出場の記録の要素"),
        ApplicationErrors.InvalidInput);

    [Fact]
    public async Task Execute_UndefinedTagSourceForUnknownMatch_ThrowsBeforeReading()
    {
        // 定義されていない値は、試合を読む前に例外にする（読んでいれば match.notFound になる）
        var harness = new Harness();
        var command = FullCommand() with { Tags = [new ReviewTagInput(_setPieceGoal, (TagSource)99)] };

        (await Should.ThrowAsync<ArgumentOutOfRangeException>(() => harness.SaveMatchReview().ExecuteAsync(command, Ct)))
            .ParamName.ShouldBe("command");

        harness.Matches.ReadCalls.ShouldBe(0);
    }

    [Fact]
    public Task Execute_PossessionNotTotal100_FailsAndKeepsSavedReview() => ShouldFailAndKeepSavedReview(
        ChangedCommand() with { Stats = new MatchStatsInput(Make.TeamStatsOf(possessionPercent: 55), Make.TeamStatsOf(possessionPercent: 44)) },
        ReviewErrors.PossessionNotTotal);

    [Fact]
    public async Task Execute_UndefinedTagSource_ThrowsBeforeChangingSavedReview()
    {
        // 定義されていない値は、プログラムの誤りなので例外。ほかの変更も入らない
        var harness = await HarnessWithSavedReview();
        var before = ReviewState.Of(harness.Reviews.Items.Single());
        var command = ChangedCommand() with { Tags = [new ReviewTagInput(_pressing, TagSource.Suggested), new ReviewTagInput(_setPieceGoal, (TagSource)99)] };

        (await Should.ThrowAsync<ArgumentOutOfRangeException>(() => harness.SaveMatchReview().ExecuteAsync(command, Ct)))
            .ParamName.ShouldBe("command");

        ReviewState.Of(harness.Reviews.Items.Single()).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    // ---- テスト用の補助 ----

    private static Harness HarnessWithFinishedMatch(int homeGoals = 2, int awayGoals = 1, TeamId? home = null, TeamId? away = null)
    {
        var harness = new Harness();
        harness.SeedFinishedMatch(homeGoals, awayGoals, home, away);
        harness.Players.Items.AddRange([Make.PlayerOf(1, Position.Defender), Make.PlayerOf(2, Position.Forward), Make.PlayerOf(3, Position.Midfielder)]);
        var oldTag = Make.TagOf(3, "古いタグ", TagKind.Good);
        oldTag.Deactivate();
        harness.Tags.Items.AddRange([
            Make.TagOf(1, "前線からのプレス", TagKind.Good, "プレス"),
            Make.TagOf(2, "セットプレーの失点", TagKind.Bad, "セットプレー"),
            oldTag,
        ]);
        return harness;
    }

    // FullCommand のレビューを保存したあとの状態。保存の回数と監査ログは数え直す
    private static async Task<Harness> HarnessWithSavedReview()
    {
        var harness = HarnessWithFinishedMatch();
        (await harness.SaveMatchReview().ExecuteAsync(FullCommand(), Ct)).ShouldSucceed();
        return harness.ResetSaveCount();
    }

    // 保存してあるレビュー（FullCommand）に、正しくない入力を送ると失敗して、レビューも保存の状態も変わらないこと
    private static async Task ShouldFailAndKeepSavedReview(SaveMatchReviewCommand command, DomainError expected)
    {
        var harness = await HarnessWithSavedReview();
        var before = ReviewState.Of(harness.Reviews.Items.Single());

        var result = await harness.SaveMatchReview().ExecuteAsync(command, Ct);

        result.ShouldFailWith(expected);
        ReviewState.Of(harness.Reviews.Items.Single()).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    // DF（選手1）と2得点の FW（選手2）が90分出て、最終点は 6.0 と 8.0。タグ2つ、メモ、両チームのスタッツ
    private static SaveMatchReviewCommand FullCommand() => Command(
        appearances: [Make.AppearanceOf(1), Make.AppearanceOf(2, goals: 2)],
        finals: [Make.FinalOf(1, 6.0m), Make.FinalOf(2, 8.0m)],
        tags: [new ReviewTagInput(_pressing, TagSource.Suggested), new ReviewTagInput(_setPieceGoal, TagSource.Manual)],
        memo: "前からのプレスがはまった。",
        stats: new MatchStatsInput(
            Make.TeamStatsOf(possessionPercent: 55, shots: 12, shotsOnTarget: 5, cornerKicks: 6, distanceKm: 115.2m, sprints: 150),
            Make.TeamStatsOf(possessionPercent: 45, shots: 8, shotsOnTarget: 3, cornerKicks: 4, distanceKm: 112.4m, sprints: 140)));

    // FullCommand から、出場の記録（FW の得点）、最終点（選手1）、タグ、メモを変えた入力
    private static SaveMatchReviewCommand ChangedCommand() => FullCommand() with
    {
        Appearances = [Make.AppearanceOf(1), Make.AppearanceOf(2, goals: 1)],
        FinalRatings = [Make.FinalOf(1, 6.5m), Make.FinalOf(2, 8.0m)],
        Tags = [new ReviewTagInput(_pressing, TagSource.Suggested)],
        Memo = "変えたメモ。",
    };

    // FullCommand の一部を null にした入力（入力の形の誤り）
    private static SaveMatchReviewCommand CommandWithNull(string nullPart) => nullPart switch
    {
        "出場の記録の一覧" => FullCommand() with { Appearances = null! },
        "出場の記録の要素" => FullCommand() with { Appearances = [Make.AppearanceOf(1), null!] },
        "最終点の一覧" => FullCommand() with { FinalRatings = null! },
        "最終点の要素" => FullCommand() with { FinalRatings = [Make.FinalOf(1, 6.0m), null!] },
        "タグの一覧" => FullCommand() with { Tags = null! },
        "タグの要素" => FullCommand() with { Tags = [new ReviewTagInput(_pressing, TagSource.Suggested), null!] },
        "ヴェルディのスタッツ" => FullCommand() with { Stats = new MatchStatsInput(null!, Make.TeamStatsOf()) },
        "相手のスタッツ" => FullCommand() with { Stats = new MatchStatsInput(Make.TeamStatsOf(), null!) },
        _ => throw new ArgumentOutOfRangeException(nameof(nullPart), nullPart, "テストの入力の誤りです。"),
    };

    private static SaveMatchReviewCommand Command(
        IReadOnlyList<AppearanceInput>? appearances = null,
        IReadOnlyList<FinalRatingInput>? finals = null,
        PlayerId? manualMvp = null,
        IReadOnlyList<ReviewTagInput>? tags = null,
        string? memo = null,
        MatchStatsInput? stats = null) =>
        new(Harness.MatchId, appearances ?? [], finals ?? [], manualMvp, tags ?? [], memo, stats);

    private static void ShouldBeSavedOnce(Harness harness)
    {
        harness.Database.SaveCount.ShouldBe(1);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    private static void ShouldHaveSavedNothing(Harness harness)
    {
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
    }

    // レビューの中身の写し（比べるため。一覧の要素は record なので、ToString で中身が並ぶ）
    private sealed record ReviewState(string Appearances, string Ratings, MvpSelection? Mvp, string Tags, string Memo, MatchStats? Stats)
    {
        public static ReviewState Of(MatchReview review) => new(
            string.Join(" | ", review.Appearances),
            string.Join(" | ", review.Ratings),
            review.Mvp,
            string.Join(" | ", review.Tags),
            review.Memo,
            review.Stats);
    }
}
