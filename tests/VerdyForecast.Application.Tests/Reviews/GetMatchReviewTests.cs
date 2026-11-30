using VerdyForecast.Application.Common;
using VerdyForecast.Application.Reviews;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Tests.Reviews;

/// <summary>
/// 画面 S3 の試合後のレビュー。試合: ヴェルディのホームで 2-1 の勝ち（指定しないとき。ID 10）。
/// 名簿: 選手1は DF の背番号4、選手2は FW の背番号9、選手3は MF の背番号7（背番号の順は 1、3、2）。
/// タグ: 1「前線からのプレス」（良い）、2「セットプレーの失点」（悪い）、3「古いタグ」（良い、使用中でない）、4「サイドの崩し」（良い）。
/// 種類と作った順は 1、3、4、2（使用中でない3は、付いているレビューでだけ選べる）。
/// 参考点（作業指示書 D6 のルール v1）: 2-1 の勝ちで、90分出た DF は 6.0＋0.5（勝ち）＝6.5、2得点の FW は 6.0＋2.0＋0.5＝8.5、
/// 出場14分の MF は付かない。
/// </summary>
public class GetMatchReviewTests
{
    private static readonly PlayerId _player1 = new(1);
    private static readonly PlayerId _player2 = new(2);
    private static readonly PlayerId _player3 = new(3);
    private static readonly TagId _pressing = new(1);
    private static readonly TagId _setPieceGoal = new(2);
    private static readonly TagId _oldTag = new(3);
    private static readonly TagId _wingPlay = new(4);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_FinishedMatchWithoutReview_ReturnsMatchAndChoices()
    {
        var harness = HarnessWithFinishedMatch();

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.MatchId.ShouldBe(Harness.MatchId);
        view.Season.ShouldBe(Season.Create("2026-27").ShouldSucceed());
        view.Kickoff.ShouldBe(Harness.Kickoff);
        view.Status.ShouldBe(MatchStatus.Finished);
        view.WasSuspended.ShouldBeFalse();
        view.VerdySide.ShouldBe(Side.Home);
        view.OpponentId.ShouldBe(Harness.Opponent);
        view.OpponentName.ShouldBe(Make.NameOf("相手のチーム"));
        view.Score.ShouldBe(Make.TeamScoreOf(2, 1));
        view.CanEdit.ShouldBeTrue();
        view.Review.ShouldBeNull();
        view.Players.ShouldBe([
            new SelectablePlayer(_player1, Make.NameOf("選手1"), ShirtNumberOf(4), Position.Defender, IsActive: true),
            new SelectablePlayer(_player3, Make.NameOf("選手3"), ShirtNumberOf(7), Position.Midfielder, IsActive: true),
            new SelectablePlayer(_player2, Make.NameOf("選手2"), ShirtNumberOf(9), Position.Forward, IsActive: true),
        ]);

        // まだレビューがないので、使用中のタグだけ（種類の順、同じ種類なら作った順）
        view.Tags.ShouldBe([
            new SelectableTag(_pressing, Make.NameOf("前線からのプレス"), TagKind.Good, IsActive: true),
            new SelectableTag(_wingPlay, Make.NameOf("サイドの崩し"), TagKind.Good, IsActive: true),
            new SelectableTag(_setPieceGoal, Make.NameOf("セットプレーの失点"), TagKind.Bad, IsActive: true),
        ]);
    }

    [Fact]
    public async Task Execute_SavedReview_ReturnsSavedValuesWithNames()
    {
        var harness = await HarnessWithSavedReview(FullCommand());

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();
        var review = view.Review.ShouldNotBeNull();

        // 背番号の順。採点がない選手（出場14分で最終点もない）は、参考点も最終点も null
        review.Appearances.ShouldBe([
            new ReviewAppearance(AppearanceOf(1), Make.NameOf("選手1"), ShirtNumberOf(4), Position.Defender, Make.RatingOf(6.5m), Make.RatingOf(6.0m)),
            new ReviewAppearance(AppearanceOf(3, minutes: 14), Make.NameOf("選手3"), ShirtNumberOf(7), Position.Midfielder, Reference: null, Final: null),
            new ReviewAppearance(AppearanceOf(2, goals: 2), Make.NameOf("選手2"), ShirtNumberOf(9), Position.Forward, Make.RatingOf(8.5m), Make.RatingOf(8.0m)),
        ]);
        review.Mvp.ShouldBe(new ReviewMvp(_player2, Make.NameOf("選手2"), IsManual: false));

        // 入れた順（悪い、良い）ではなく、種類の順
        review.Tags.ShouldBe([
            new ReviewTagDetails(_pressing, Make.NameOf("前線からのプレス"), TagKind.Good, TagSource.Suggested, IsActive: true),
            new ReviewTagDetails(_setPieceGoal, Make.NameOf("セットプレーの失点"), TagKind.Bad, TagSource.Manual, IsActive: true),
        ]);
        review.Memo.ShouldBe("前からのプレスがはまった。");
        var stats = review.Stats.ShouldNotBeNull();
        stats.Verdy.ShouldBe(TeamStatsOf(55, 12, 5, 6, 115.2m, null));
        stats.Opponent.ShouldBe(TeamStatsOf(45, 8, 3, null, null, null));

        // レビューがあっても、使用中でないタグ3は、このレビューに付いていないので選べない
        view.Tags.Select(t => t.TagId).ShouldBe([_pressing, _wingPlay, _setPieceGoal]);
    }

    [Fact]
    public async Task Execute_PartialRatings_ReturnsReferenceOnlyOrFinalOnly()
    {
        // 最終点をまだ付けていない選手（参考点だけ）と、出場15分未満で最終点だけの選手。どちらも、ないほうは null のまま返す
        // （ないほうを、もう片方で埋めると、そのまま保存し直したときに、付けていない最終点ができたり、付けた最終点が消えたりする）
        var harness = await HarnessWithSavedReview(Command(
            appearances: [Make.AppearanceOf(1), Make.AppearanceOf(2, goals: 2), Make.AppearanceOf(3, minutes: 14)],
            finals: [Make.FinalOf(1, 6.0m), Make.FinalOf(3, 5.5m)]));

        var review = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed().Review.ShouldNotBeNull();

        review.Appearances.Select(a => (a.Appearance.PlayerId, a.Reference, a.Final)).ShouldBe([
            (_player1, Make.RatingOf(6.5m), Make.RatingOf(6.0m)),
            (_player3, null, Make.RatingOf(5.5m)),
            (_player2, Make.RatingOf(8.5m), null),
        ]);
    }

    [Fact]
    public async Task Execute_ManualMvp_ReturnsIsManual()
    {
        var harness = await HarnessWithSavedReview(FullCommand() with { ManualMvp = _player1 });

        var review = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed().Review.ShouldNotBeNull();

        review.Mvp.ShouldBe(new ReviewMvp(_player1, Make.NameOf("選手1"), IsManual: true));
    }

    [Fact]
    public async Task Execute_ReviewWithOnlyMemo_ReturnsEmptyListsAndNulls()
    {
        var harness = await HarnessWithSavedReview(Command(memo: "メモだけ。"));

        var review = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed().Review.ShouldNotBeNull();

        review.Appearances.ShouldBeEmpty();
        review.Mvp.ShouldBeNull();
        review.Tags.ShouldBeEmpty();
        review.Memo.ShouldBe("メモだけ。");
        review.Stats.ShouldBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Execute_ReadAndSaveAgain_ReturnsUnchanged(bool manualMvp)
    {
        // 画面が、取得した値をそのまま送り返しても、何も変わらない（保存は全体の置き換えなので、取得に抜けがあると、その値が消える）。
        // 保存したあとに、出場した選手が退団し、付けたタグを使用中でなくした過去のレビューでも同じ
        var command = RoundTripCommand() with { ManualMvp = manualMvp ? _player1 : null };
        var harness = await HarnessWithSavedReview(command);
        var before = ReviewState.Of(harness.Reviews.Items.Single());
        harness.Players.Items.Single(p => p.Id == _player3).Deactivate();
        harness.Tags.Items.Single(t => t.Id == _pressing).Deactivate();

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();
        var result = await harness.SaveMatchReview().ExecuteAsync(CommandFrom(view), Ct);

        result.ShouldSucceed().ShouldBe(SaveKind.Unchanged);
        ReviewState.Of(harness.Reviews.Items.Single()).ShouldBe(before);
        ShouldHaveSavedNothing(harness);
    }

    [Fact]
    public async Task Execute_InactiveTagAttached_IsSelectableOnlyForThatReview()
    {
        // 使用中でなくしたタグ3は、付いているレビュー（試合10）でだけ選べる。レビューのない試合11では選べない
        var harness = HarnessWithFinishedMatch();
        var oldTag = harness.Tags.Items.Single(t => t.Id == _oldTag);
        oldTag.Activate();
        (await harness.SaveMatchReview().ExecuteAsync(Command(tags: [new ReviewTagInput(_oldTag, TagSource.Manual)]), Ct)).ShouldSucceed();
        oldTag.Deactivate();
        harness.SeedMatch(11, Harness.Kickoff.AddDays(7), Harness.Verdy, Harness.OtherTeam, score: (1, 1));

        var tagged = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();
        var other = (await harness.GetMatchReview().ExecuteAsync(new MatchId(11), Ct)).ShouldSucceed();

        tagged.Review.ShouldNotBeNull().Tags.ShouldBe([
            new ReviewTagDetails(_oldTag, Make.NameOf("古いタグ"), TagKind.Good, TagSource.Manual, IsActive: false),
        ]);
        tagged.Tags.Select(t => t.TagId).ShouldBe([_pressing, _oldTag, _wingPlay, _setPieceGoal]);
        tagged.Tags.Single(t => t.TagId == _oldTag).IsActive.ShouldBeFalse();
        other.Tags.Select(t => t.TagId).ShouldBe([_pressing, _wingPlay, _setPieceGoal]);
    }

    [Fact]
    public async Task Execute_InactivePlayer_IsSelectableAndMarkedInactive()
    {
        // 退団した選手も、過去の試合のレビューのために選べる（保存でも、在籍中かどうかは見ない）
        var harness = HarnessWithFinishedMatch();
        harness.Players.Items.Single(p => p.Id == _player3).Deactivate();

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.Players.Single(p => p.PlayerId == _player3).IsActive.ShouldBeFalse();
        view.Players.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Execute_SameShirtNumberOrSameKind_OrdersById()
    {
        // 選手と出場の記録は背番号の順で、同じ番号（退団した選手の番号を、新しい選手が付けたとき）なら選手の ID の順。
        // タグは種類の順で、同じ種類なら作った順（ID の順）。名簿とマスタの読み出しの順（ポートでは決めていない）や、名前の順にはしない。
        // 選手5（背番号4）とタグ5「守備の切り替え」（良い）は、ID の順に逆らって先頭に入れる。レビューにはタグ4、2、1 の順で付ける
        var harness = HarnessWithFinishedMatch();
        harness.Players.Items.Insert(0, Make.PlayerOf(5, Position.Forward, shirtNumber: 4));
        harness.Players.Items.Add(Make.PlayerOf(6, Position.Forward, shirtNumber: 1));
        harness.Tags.Items.Insert(0, Make.TagOf(5, "守備の切り替え", TagKind.Good));
        var command = Command(
            appearances: [Make.AppearanceOf(5), Make.AppearanceOf(1), Make.AppearanceOf(6)],
            tags: [new ReviewTagInput(_wingPlay, TagSource.Manual), new ReviewTagInput(_setPieceGoal, TagSource.Manual), new ReviewTagInput(_pressing, TagSource.Suggested)]);
        (await harness.SaveMatchReview().ExecuteAsync(command, Ct)).ShouldSucceed();

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.Players.Select(p => p.PlayerId.Value).ShouldBe([6, 1, 5, 3, 2]);
        var review = view.Review.ShouldNotBeNull();
        review.Appearances.Select(a => a.Appearance.PlayerId.Value).ShouldBe([6, 1, 5]);
        review.Tags.Select(t => t.TagId.Value).ShouldBe([1, 4, 2]);
        view.Tags.Select(t => t.TagId.Value).ShouldBe([1, 4, 5, 2]);
    }

    [Fact]
    public async Task Execute_ScoreAndShirtNumbersChangedAfterSave_ReturnsSavedReferenceScoresAndMvp()
    {
        // 参考点と自動の MVP は、保存したときの値を返す（取得では計算し直さない）。保存したあとに、スコアが 1-1 に訂正され、
        // 背番号も入れ替わった。計算し直すと、参考点は 6.0 ずつに、MVP（最終点などが同じで、背番号の小さいほう）は選手3になる
        var harness = await HarnessWithStaleReview();
        var before = ReviewState.Of(harness.Reviews.Items.Single());

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.Score.ShouldBe(Make.TeamScoreOf(1, 1));
        var review = view.Review.ShouldNotBeNull();
        review.Appearances.Select(a => (a.Appearance.PlayerId, a.ShirtNumber, a.Reference)).ShouldBe([
            (_player3, ShirtNumberOf(2), Make.RatingOf(6.5m)),
            (_player1, ShirtNumberOf(8), Make.RatingOf(6.5m)),
        ]);
        review.Mvp.ShouldBe(new ReviewMvp(_player1, Make.NameOf("選手1"), IsManual: false));
        ReviewState.Of(harness.Reviews.Items.Single()).ShouldBe(before);
    }

    [Fact]
    public async Task Execute_ScheduledMatch_CannotEditAndHasNoScore()
    {
        var harness = HarnessWithPlayersAndTags();
        harness.SeedScheduledMatch();

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.Status.ShouldBe(MatchStatus.Scheduled);
        view.Score.ShouldBeNull();
        view.CanEdit.ShouldBeFalse();
        view.Review.ShouldBeNull();
        view.Players.Count.ShouldBe(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Execute_PostponedOrSuspendedMatch_CannotEdit(bool suspended)
    {
        // 延期中の試合と、始まってから中断して日時がまだ決まっていない試合（どちらも状態は延期で、スコアはない）。レビューは保存できない
        var harness = HarnessWithPlayersAndTags();
        var match = harness.SeedScheduledMatch();
        (suspended ? match.Suspend() : match.Postpone()).ShouldSucceed();

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        (view.Status, view.WasSuspended, view.Score, view.CanEdit).ShouldBe((MatchStatus.Postponed, suspended, null, false));
    }

    [Fact]
    public async Task Execute_VerdyAway_ReturnsScoreFromVerdysSideAndHomeTeamAsOpponent()
    {
        // アウェイで 3-0 の勝ち（ホームから見て 0-3）
        var harness = HarnessWithFinishedMatch(homeGoals: 0, awayGoals: 3, home: Harness.OtherTeam, away: Harness.Verdy);

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        view.VerdySide.ShouldBe(Side.Away);
        view.OpponentId.ShouldBe(Harness.OtherTeam);
        view.OpponentName.ShouldBe(Make.NameOf("ほかのチーム"));
        view.Score.ShouldBe(Make.TeamScoreOf(3, 0));
    }

    [Fact]
    public async Task Execute_SuspendedThenFinishedMatch_ReturnsWasSuspendedAndCanEdit()
    {
        // 始まってから中断して、日時を決め直してから終わった試合。答え合わせはしないが、レビューは入れられる
        var harness = HarnessWithPlayersAndTags();
        var match = harness.SeedScheduledMatch();
        match.Suspend().ShouldSucceed();
        match.Reschedule(KickoffTime.From(Harness.Kickoff.AddDays(3))).ShouldSucceed();
        match.RecordResult(Score.Create(1, 0).ShouldSucceed()).ShouldSucceed();

        var view = (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        (view.WasSuspended, view.Status, view.Kickoff, view.CanEdit).ShouldBe((true, MatchStatus.Finished, Harness.Kickoff.AddDays(3), true));
    }

    [Fact]
    public async Task Execute_WritesNothing()
    {
        // 保存したあとに参考点と MVP の材料が変わったレビューでも、取得はレビューを変えない（変えると、計算し直した値が見えてしまう）
        var harness = await HarnessWithStaleReview();
        var before = ReviewState.Of(harness.Reviews.Items.Single());

        (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldSucceed();

        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.AuditLog.Entries.ShouldBeEmpty();
        ReviewState.Of(harness.Reviews.Items.Single()).ShouldBe(before);
    }

    // ---- 失敗 ----

    [Fact]
    public async Task Execute_MatchNotFound_Fails()
    {
        var harness = HarnessWithPlayersAndTags();

        (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldFailWith(ApplicationErrors.MatchNotFound);
    }

    [Fact]
    public async Task Execute_VerdyNotRegistered_Fails()
    {
        var harness = new Harness(registerVerdy: false);
        harness.SeedFinishedMatch(1, 0, home: Harness.Opponent, away: Harness.OtherTeam);

        (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
    }

    [Fact]
    public async Task Execute_NotVerdyMatch_Fails()
    {
        var harness = HarnessWithFinishedMatch(home: Harness.Opponent, away: Harness.OtherTeam);

        (await harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct)).ShouldFailWith(ReviewErrors.NotVerdyMatch);
    }

    [Fact]
    public async Task Execute_OpponentTeamMissing_Throws()
    {
        // 試合のチームは、チームの表にある（DB の外部キー）。ないのはデータかプログラムの誤りなので、例外にする
        var harness = HarnessWithFinishedMatch();
        harness.Teams.Items.RemoveAll(t => t.Id == Harness.Opponent);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct));
    }

    [Fact]
    public async Task Execute_ReviewPlayerMissingFromRoster_Throws()
    {
        // 名簿の選手は消さない（在籍中でなくするだけ）ので、レビューの選手が名簿にないのは、データかプログラムの誤り
        var harness = await HarnessWithSavedReview(FullCommand());
        harness.Players.Items.RemoveAll(p => p.Id == _player3);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct));
    }

    [Fact]
    public async Task Execute_ReviewTagMissingFromMasters_Throws()
    {
        // タグも消さない（使用中でなくするだけ）
        var harness = await HarnessWithSavedReview(FullCommand());
        harness.Tags.Items.RemoveAll(t => t.Id == _setPieceGoal);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.GetMatchReview().ExecuteAsync(Harness.MatchId, Ct));
    }

    private static Harness HarnessWithPlayersAndTags()
    {
        var harness = new Harness();
        harness.Players.Items.AddRange([
            Make.PlayerOf(1, Position.Defender, shirtNumber: 4),
            Make.PlayerOf(2, Position.Forward, shirtNumber: 9),
            Make.PlayerOf(3, Position.Midfielder, shirtNumber: 7),
        ]);
        var oldTag = Make.TagOf(3, "古いタグ", TagKind.Good);
        oldTag.Deactivate();
        harness.Tags.Items.AddRange([
            Make.TagOf(1, "前線からのプレス", TagKind.Good, "プレス"),
            Make.TagOf(2, "セットプレーの失点", TagKind.Bad, "セットプレー"),
            oldTag,
            Make.TagOf(4, "サイドの崩し", TagKind.Good, "サイド"),
        ]);
        return harness;
    }

    private static Harness HarnessWithFinishedMatch(int homeGoals = 2, int awayGoals = 1, TeamId? home = null, TeamId? away = null)
    {
        var harness = HarnessWithPlayersAndTags();
        harness.SeedFinishedMatch(homeGoals, awayGoals, home, away);
        return harness;
    }

    // レビューを保存したあとの状態。保存の回数と監査ログは数え直す
    private static async Task<Harness> HarnessWithSavedReview(SaveMatchReviewCommand command)
    {
        var harness = HarnessWithFinishedMatch();
        (await harness.SaveMatchReview().ExecuteAsync(command, Ct)).ShouldSucceed();
        return harness.ResetSaveCount();
    }

    // 選手1（DF、背番号4）と選手3（MF、背番号7）が90分出て、最終点はどちらも 6.5 のレビューを保存したあとの状態。
    // 2-1 の勝ちなので参考点はどちらも 6.5。自動の MVP は、最終点・得点・アシスト・出場時間が同じなので、背番号の小さい選手1。
    // そのあとに、スコアを 1-1 に訂正し、背番号を選手1は8、選手3は2に変えた（計算し直すと、参考点はどちらも 6.0、MVP は選手3になる）
    private static async Task<Harness> HarnessWithStaleReview()
    {
        var harness = await HarnessWithSavedReview(Command(
            appearances: [Make.AppearanceOf(1), Make.AppearanceOf(3)],
            finals: [Make.FinalOf(1, 6.5m), Make.FinalOf(3, 6.5m)]));
        harness.Matches.Items.Single().RecordResult(Score.Create(1, 1).ShouldSucceed()).ShouldSucceed();
        var player1 = harness.Players.Items.Single(p => p.Id == _player1);
        player1.Update(player1.Name, ShirtNumberOf(8), player1.Position);
        var player3 = harness.Players.Items.Single(p => p.Id == _player3);
        player3.Update(player3.Name, ShirtNumberOf(2), player3.Position);
        return harness;
    }

    // DF（選手1）と2得点の FW（選手2）が90分、MF（選手3）が14分出て、最終点は 6.0 と 8.0。タグ2つ（悪い、良いの順に入れる）、メモ、
    // 一部の項目だけ入れた両チームのスタッツ
    private static SaveMatchReviewCommand FullCommand() => Command(
        appearances: [Make.AppearanceOf(1), Make.AppearanceOf(2, goals: 2), Make.AppearanceOf(3, minutes: 14)],
        finals: [Make.FinalOf(1, 6.0m), Make.FinalOf(2, 8.0m)],
        tags: [new ReviewTagInput(_setPieceGoal, TagSource.Manual), new ReviewTagInput(_pressing, TagSource.Suggested)],
        memo: "前からのプレスがはまった。",
        stats: new MatchStatsInput(
            Make.TeamStatsOf(possessionPercent: 55, shots: 12, shotsOnTarget: 5, cornerKicks: 6, distanceKm: 115.2m),
            Make.TeamStatsOf(possessionPercent: 45, shots: 8, shotsOnTarget: 3)));

    // 取得が、どの値も落とさないことを確かめるための入力。出場の記録の6つの値と、両チームのスタッツの6つの値は、どれも既定値と違う値。
    // 採点は、参考点と最終点の両方がある選手1、参考点だけの選手2（最終点をまだ付けていない）、最終点だけの選手3（出場15分未満）
    private static SaveMatchReviewCommand RoundTripCommand() => FullCommand() with
    {
        Appearances = [
            Make.AppearanceOf(1, minutes: 88, goals: 1, assists: 1, yellowCards: 2, sentOff: true, ownGoals: 1),
            Make.AppearanceOf(2, goals: 2),
            Make.AppearanceOf(3, minutes: 14, yellowCards: 1),
        ],
        FinalRatings = [Make.FinalOf(1, 6.0m), Make.FinalOf(3, 5.5m)],
        Stats = new MatchStatsInput(
            Make.TeamStatsOf(possessionPercent: 55, shots: 12, shotsOnTarget: 5, cornerKicks: 6, distanceKm: 115.2m, sprints: 120),
            Make.TeamStatsOf(possessionPercent: 45, shots: 8, shotsOnTarget: 3, cornerKicks: 2, distanceKm: 110.4m, sprints: 98)),
    };

    // 取得した値から、保存の入力を作る（画面が、取得した値をそのまま送り返すとき）
    private static SaveMatchReviewCommand CommandFrom(MatchReviewView view)
    {
        var review = view.Review.ShouldNotBeNull();
        return new SaveMatchReviewCommand(
            view.MatchId,
            [.. review.Appearances.Select(a => new AppearanceInput(
                a.Appearance.PlayerId,
                a.Appearance.Minutes,
                a.Appearance.Goals,
                a.Appearance.Assists,
                a.Appearance.YellowCards,
                a.Appearance.SentOff,
                a.Appearance.OwnGoals))],
            [.. review.Appearances.Where(a => a.Final is not null).Select(a => new FinalRatingInput(a.Appearance.PlayerId, a.Final!.Value))],
            review.Mvp is { IsManual: true } mvp ? mvp.PlayerId : null,
            [.. review.Tags.Select(t => new ReviewTagInput(t.TagId, t.Source))],
            review.Memo,
            review.Stats is { } stats ? new MatchStatsInput(StatsInputOf(stats.Verdy), StatsInputOf(stats.Opponent)) : null);
    }

    private static TeamStatsInput StatsInputOf(TeamMatchStats stats) =>
        new(stats.PossessionPercent, stats.Shots, stats.ShotsOnTarget, stats.CornerKicks, stats.DistanceKm, stats.Sprints);

    private static SaveMatchReviewCommand Command(
        IReadOnlyList<AppearanceInput>? appearances = null,
        IReadOnlyList<FinalRatingInput>? finals = null,
        IReadOnlyList<ReviewTagInput>? tags = null,
        string? memo = null,
        MatchStatsInput? stats = null) =>
        new(Harness.MatchId, appearances ?? [], finals ?? [], ManualMvp: null, tags ?? [], memo, stats);

    private static PlayerAppearance AppearanceOf(int playerId, int minutes = 90, int goals = 0) =>
        PlayerAppearance.Create(new PlayerId(playerId), minutes, goals, 0, 0, false, 0).ShouldSucceed();

    private static ShirtNumber ShirtNumberOf(int value) => ShirtNumber.Create(value).ShouldSucceed();

    private static TeamMatchStats TeamStatsOf(int? possession, int? shots, int? shotsOnTarget, int? cornerKicks, decimal? distanceKm, int? sprints) =>
        TeamMatchStats.Create(possession, shots, shotsOnTarget, cornerKicks, distanceKm, sprints).ShouldSucceed();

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
