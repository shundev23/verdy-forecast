using VerdyForecast.Application.Common;
using VerdyForecast.Application.MatchList;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Reviews;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;

namespace VerdyForecast.Application.Tests.MatchList;

/// <summary>
/// 画面 S5 の試合一覧。時計は、2026年12月5日 05:00 UTC（Harness のキックオフ）の1日前から始まる。
/// 日程（指定しないとき）:
/// 2025年（すべて終わった）: 1 ヴェルディ 1-0 相手（3月1日）、2 ほかのチーム 2-2 ヴェルディ（4月1日）。
/// 2026-27年: 11 相手 0-3 ヴェルディ（11月28日、終わった）、10 ヴェルディ 対 相手（12月5日、予定）、12 ヴェルディ 対 ほかのチーム（12月12日、予定）、
/// 20 相手 対 ほかのチーム（12月6日。ヴェルディの試合ではない）。
/// 2024年: 30 相手 1-1 ほかのチーム（Elo のためだけに取り込んだ、ヴェルディの試合のないシーズン）。
/// </summary>
public class ListMatchesTests
{
    private static readonly Season _season2024 = SeasonOf("2024");
    private static readonly Season _season2025 = SeasonOf("2025");
    private static readonly Season _season2026 = SeasonOf("2026-27");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NoMatches_ReturnsNull()
    {
        // まだ何も取り込んでいない（本番を始めたとき）。チームは取り込みで足すので、ヴェルディのチームもまだないが、設定の誤りにはしない
        var harness = new Harness(registerVerdy: false);

        (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldBeNull();
    }

    [Fact]
    public async Task Execute_OnlyOtherTeamsMatches_ReturnsNull()
    {
        var harness = new Harness();
        harness.SeedMatch(30, new DateTimeOffset(2024, 3, 1, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.OtherTeam, (1, 1), "2024");

        (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldBeNull();
    }

    [Fact]
    public async Task Execute_VerdyNotRegistered_Fails()
    {
        // 試合があるのにヴェルディのチームがないのは、設定の誤り（画面 S1 と同じ）
        var harness = new Harness(registerVerdy: false);
        harness.SeedMatch(30, new DateTimeOffset(2024, 3, 1, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.OtherTeam, (1, 1), "2024");

        (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("25")]
    [InlineData("2026-28")]
    [InlineData("1992")]
    public async Task Execute_MalformedSeasonWithNoMatches_FailsWithInvalidSeason(string season)
    {
        // 形の正しくないシーズンは、何かを読む前に断る（試合がまだなくても null にしない。作業指示書 3-3）
        var harness = new Harness(registerVerdy: false);

        (await harness.ListMatches().ExecuteAsync(season, Ct)).ShouldFailWith(MatchErrors.InvalidSeason);
        harness.Matches.ReadCalls.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_MalformedSeasonWithoutVerdyTeam_FailsWithInvalidSeason()
    {
        // 設定の誤り（ヴェルディのチームがない）より先に、入力の誤りを伝える
        var harness = new Harness(registerVerdy: false);
        harness.SeedMatch(30, new DateTimeOffset(2024, 3, 1, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.OtherTeam, (1, 1), "2024");

        (await harness.ListMatches().ExecuteAsync("abc", Ct)).ShouldFailWith(MatchErrors.InvalidSeason);
    }

    [Fact]
    public async Task Execute_SeasonWithSurroundingSpaces_IsTrimmed()
    {
        var harness = HarnessWithSchedule();

        var view = (await harness.ListMatches().ExecuteAsync(" 2025 ", Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Season.ShouldBe(_season2025);
    }

    [Fact]
    public async Task Execute_NoSeasonGiven_ShowsSeasonOfLatestFinishedMatch()
    {
        // 選べるのは、ヴェルディの試合があるシーズンだけ（2024年は出ない）。ほかのチーム同士の試合（20）は出ない
        var harness = HarnessWithSchedule();

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Seasons.ShouldBe([_season2025, _season2026]);
        view.Season.ShouldBe(_season2026);
        view.Matches.Select(m => m.MatchId.Value).ShouldBe([11, 10, 12]);
    }

    [Fact]
    public async Task Execute_NextSeasonScheduleImported_StillShowsSeasonWithFinishedMatches()
    {
        // シーズンの合間に、次のシーズンの日程が入っても、終わった試合のある今のシーズンを開く
        var harness = HarnessWithSchedule();
        harness.SeedMatch(40, new DateTimeOffset(2027, 8, 7, 10, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.Opponent, season: "2027-28");

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Seasons.ShouldBe([_season2025, _season2026, SeasonOf("2027-28")]);
        view.Season.ShouldBe(_season2026);
    }

    [Fact]
    public async Task Execute_NoFinishedMatchYet_ShowsLatestSeason()
    {
        var harness = new Harness();
        harness.SeedMatch(10, Harness.Kickoff, Harness.Verdy, Harness.Opponent);
        harness.SeedMatch(40, new DateTimeOffset(2027, 8, 7, 10, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.Opponent, season: "2027-28");

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Season.ShouldBe(SeasonOf("2027-28"));
        view.Matches.Select(m => m.MatchId.Value).ShouldBe([40]);
    }

    [Fact]
    public async Task Execute_LatestFinishedMatchesAtSameKickoff_ShowsSeasonOfLargerMatchId()
    {
        // 日時が同じなら、試合の ID の大きいほうのシーズン（毎回同じシーズンを開くため）。シーズンの名前は作り物。
        // 読み出しの順（ポートでは決めていない）に頼らないことを確かめるため、ID の小さいほうを先に入れる
        var harness = new Harness();
        var kickoff = new DateTimeOffset(2026, 11, 28, 5, 0, 0, TimeSpan.Zero);
        harness.SeedMatch(50, kickoff, Harness.OtherTeam, Harness.Verdy, (0, 0), "2026");
        harness.SeedMatch(51, kickoff, Harness.Verdy, Harness.Opponent, (1, 0), "2026-27");

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Season.ShouldBe(_season2026);
    }

    [Fact]
    public async Task Execute_SeasonGiven_ShowsThatSeason()
    {
        var harness = HarnessWithSchedule();

        var view = (await harness.ListMatches().ExecuteAsync(_season2025.Value, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Season.ShouldBe(_season2025);
        view.Matches.Select(m => m.MatchId.Value).ShouldBe([1, 2]);
    }

    [Fact]
    public async Task Execute_SeasonWithoutVerdyMatches_ReturnsEmptyList()
    {
        // ヴェルディの試合がないシーズン（Elo のためだけに取り込んだシーズンなど）は、失敗にせず空の一覧
        var harness = HarnessWithSchedule();

        var view = (await harness.ListMatches().ExecuteAsync(_season2024.Value, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Season.ShouldBe(_season2024);
        view.Matches.ShouldBeEmpty();
        view.Seasons.ShouldBe([_season2025, _season2026]);
    }

    [Fact]
    public async Task Execute_Seasons_AreInOrderOfFirstMatchThenName()
    {
        // シーズンは、最初のヴェルディの試合の日時の順（名前の順ではない）。同じ日時なら名前の順。名前は、順番が逆になるように選んだ作り物
        var harness = new Harness();
        harness.SeedMatch(61, new DateTimeOffset(2026, 8, 1, 10, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.Opponent, season: "2026-27");
        harness.SeedMatch(60, new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.Opponent, season: "2027");
        harness.SeedMatch(63, new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.OtherTeam, season: "2029");
        harness.SeedMatch(62, new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.Verdy, season: "2028");

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Seasons.Select(s => s.Value).ShouldBe(["2027", "2026-27", "2028", "2029"]);
    }

    [Fact]
    public async Task Execute_MatchesAtSameKickoff_AreInMatchIdOrder()
    {
        var harness = new Harness();
        harness.SeedMatch(72, Harness.Kickoff, Harness.Verdy, Harness.Opponent);
        harness.SeedMatch(71, Harness.Kickoff, Harness.OtherTeam, Harness.Verdy);
        harness.SeedMatch(70, Harness.Kickoff.AddDays(-7), Harness.Verdy, Harness.OtherTeam);

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Matches.Select(m => m.MatchId.Value).ShouldBe([70, 71, 72]);
    }

    [Fact]
    public async Task Execute_Rows_ReturnMatchFromVerdysSide()
    {
        var harness = HarnessWithSchedule();

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        // アウェイで 0-3 の勝ち（ホームから見て 0-3）と、ホームの予定の試合
        var away = view.Matches.Single(m => m.MatchId.Value == 11);
        (away.Kickoff, away.Status, away.VerdySide, away.OpponentId, away.OpponentName, away.Score, away.WasSuspended, away.IsOpenForPredictions)
            .ShouldBe((new DateTimeOffset(2026, 11, 28, 5, 0, 0, TimeSpan.Zero), MatchStatus.Finished, Side.Away, Harness.Opponent, Make.NameOf("相手のチーム"), Make.TeamScoreOf(3, 0), false, false));
        var home = view.Matches.Single(m => m.MatchId.Value == 10);
        (home.Kickoff, home.Status, home.VerdySide, home.OpponentId, home.OpponentName, home.Score, home.IsOpenForPredictions)
            .ShouldBe((Harness.Kickoff, MatchStatus.Scheduled, Side.Home, Harness.Opponent, Make.NameOf("相手のチーム"), (TeamScore?)null, true));
        view.Matches.Single(m => m.MatchId.Value == 12).OpponentName.ShouldBe(Make.NameOf("ほかのチーム"));
    }

    [Fact]
    public async Task Execute_SuspendedAndRescheduledMatch_IsNotOpenAndMarked()
    {
        // 始まってから中断して、日時を決め直した試合。予定の状態で、キックオフは先だが、予想は入れられない（3-2c）
        var harness = HarnessWithSchedule();
        var match = harness.Matches.Items.Single(m => m.Id.Value == 10);
        match.Suspend().ShouldSucceed();
        match.Reschedule(KickoffTime.From(Harness.Kickoff.AddDays(3))).ShouldSucceed();

        var row = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull().Matches.Single(m => m.MatchId.Value == 10);

        (row.Status, row.WasSuspended, row.IsOpenForPredictions).ShouldBe((MatchStatus.Scheduled, true, false));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public async Task Execute_AroundKickoff_IsOpenUntilKickoff(int secondsFromKickoff, bool open)
    {
        // 試合10（予定のまま）。キックオフちょうどから、予想は入れられない（画面 S1、S2 と同じ境目）
        var harness = HarnessWithSchedule();
        harness.SetClockToKickoff(secondsFromKickoff);

        var row = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull().Matches.Single(m => m.MatchId.Value == 10);

        (row.Status, row.IsOpenForPredictions).ShouldBe((MatchStatus.Scheduled, open));
    }

    [Fact]
    public async Task Execute_ClockAdvancingAtKickoff_JudgesEveryRowAtSameTime()
    {
        // 時計を読むたびに1目盛り進める。読み始めは試合10のキックオフの1目盛り前。どの行も、最初に読んだ時刻で決める
        var harness = HarnessWithSchedule();
        harness.Clock.SetUtcNow(Harness.Kickoff.AddTicks(-1));
        harness.Clock.AutoAdvanceAmount = TimeSpan.FromTicks(1);

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Matches.Single(m => m.MatchId.Value == 10).IsOpenForPredictions.ShouldBeTrue();
    }

    [Fact]
    public async Task Execute_Predictions_ReturnSummaries()
    {
        // 試合10: 勝ち 2-1 を入れて、モデルの予想を見たあとに、引き分け 1-1 に変えた。試合12: 勝ち 1-0 を入れて、見たが変えていない。
        // 試合13: 負け 0-1 を入れて、まだ見ていない。試合11（終わった試合）には予想がない
        var harness = HarnessWithSchedule();
        harness.SeedMatch(13, Harness.Kickoff.AddDays(14), Harness.OtherTeam, Harness.Verdy);
        await SavePredictionAsync(harness, 10, TeamOutcome.Win, 2, 1);
        await SavePredictionAsync(harness, 12, TeamOutcome.Win, 1, 0);
        await SavePredictionAsync(harness, 13, TeamOutcome.Loss, 0, 1);
        harness.Predictions.Items.Single(p => p.MatchId.Value == 10).RecordModelRevealed(harness.Clock);
        harness.Predictions.Items.Single(p => p.MatchId.Value == 12).RecordModelRevealed(harness.Clock);
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await SavePredictionAsync(harness, 10, TeamOutcome.Draw, 1, 1);

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Matches.Select(m => (m.MatchId.Value, m.Prediction)).ShouldBe([
            (11, null),
            (10, new MatchListPrediction(TeamOutcome.Draw, Make.TeamScoreOf(1, 1), ModelRevealed: true, ChangedAfterModelRevealed: true)),
            (12, new MatchListPrediction(TeamOutcome.Win, Make.TeamScoreOf(1, 0), ModelRevealed: true, ChangedAfterModelRevealed: false)),
            (13, new MatchListPrediction(TeamOutcome.Loss, Make.TeamScoreOf(0, 1), ModelRevealed: false, ChangedAfterModelRevealed: false)),
        ]);
    }

    [Fact]
    public async Task Execute_Reviews_ReturnMvpOrNoMvp()
    {
        // 2025年の試合1のレビューは、最終点を付けた選手7が自動の MVP。試合2のレビューはメモだけで、MVP がいない
        var harness = HarnessWithSchedule();
        harness.Players.Items.AddRange([Make.PlayerOf(7, Position.Forward), Make.PlayerOf(8, Position.Defender)]);
        (await harness.SaveMatchReview().ExecuteAsync(ReviewCommand(1, [Make.AppearanceOf(7), Make.AppearanceOf(8)], [Make.FinalOf(7, 7.0m)]), Ct)).ShouldSucceed();
        (await harness.SaveMatchReview().ExecuteAsync(ReviewCommand(2, [], [], memo: "メモだけ。"), Ct)).ShouldSucceed();

        var view = (await harness.ListMatches().ExecuteAsync(_season2025.Value, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Matches.Single(m => m.MatchId.Value == 1).Review.ShouldBe(new MatchListReview(new MatchListMvp(new PlayerId(7), Make.NameOf("選手7"))));
        view.Matches.Single(m => m.MatchId.Value == 2).Review.ShouldBe(new MatchListReview(Mvp: null));
    }

    [Fact]
    public async Task Execute_MatchWithoutReview_HasNoReview()
    {
        var harness = HarnessWithSchedule();

        var view = (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Matches.ShouldAllBe(m => m.Review == null);
    }

    [Fact]
    public async Task Execute_ShirtNumbersChangedAfterSave_ReturnsSavedMvp()
    {
        // MVP は、保存したときの値を返す（取得では決め直さない。画面 S3 と同じ）。選手7（背番号7）と選手8（背番号8）の最終点などが同じで、
        // 背番号の小さい選手7が自動の MVP。保存したあとに背番号を入れ替えたので、決め直すと選手8になる
        var harness = await HarnessWithStaleReviewAsync();

        var view = (await harness.ListMatches().ExecuteAsync(_season2025.Value, Ct)).ShouldSucceed().ShouldNotBeNull();

        view.Matches.Single(m => m.MatchId.Value == 1).Review.ShouldBe(new MatchListReview(new MatchListMvp(new PlayerId(7), Make.NameOf("選手7"))));
    }

    [Fact]
    public async Task Execute_ReadsPredictionsAndReviewsOfSeasonTogether()
    {
        // 試合ごとに読まず、出すシーズンの試合をまとめて1回で読む（作業指示書 3-2d）。ほかのシーズンの試合は頼まない
        var harness = HarnessWithSchedule();

        (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed();

        harness.Predictions.FindByMatchCalls.ShouldBe(0);
        harness.Reviews.FindByMatchCalls.ShouldBe(0);
        harness.Predictions.ListByMatchesRequests.ShouldHaveSingleItem().Select(id => id.Value).Order().ShouldBe([10, 11, 12]);
        harness.Reviews.ListByMatchesRequests.ShouldHaveSingleItem().Select(id => id.Value).Order().ShouldBe([10, 11, 12]);
    }

    [Fact]
    public async Task Execute_WritesNothing()
    {
        // 読んだ予想とレビューを変えない（保存したあとに MVP の材料が変わったレビューでも、決め直さない）
        var harness = await HarnessWithStaleReviewAsync();
        await SavePredictionAsync(harness, 10, TeamOutcome.Win, 2, 1);
        harness.ResetSaveCount();
        var review = harness.Reviews.Items.Single();
        var before = (string.Join(" | ", review.Ratings), review.Mvp);

        (await harness.ListMatches().ExecuteAsync(season: null, Ct)).ShouldSucceed();
        (await harness.ListMatches().ExecuteAsync(_season2025.Value, Ct)).ShouldSucceed();

        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
        harness.Predictions.Items.Single().ModelRevealedAt.ShouldBeNull();
        (string.Join(" | ", review.Ratings), review.Mvp).ShouldBe(before);
    }

    // ---- データの誤り ----

    [Fact]
    public async Task Execute_OpponentTeamMissing_Throws()
    {
        // 試合のチームは、チームの表にある（DB の外部キー）。ないのはデータかプログラムの誤りなので、例外にする
        var harness = HarnessWithSchedule();
        harness.Teams.Items.RemoveAll(t => t.Id == Harness.OtherTeam);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.ListMatches().ExecuteAsync(season: null, Ct));
    }

    [Fact]
    public async Task Execute_MvpMissingFromRoster_Throws()
    {
        // 名簿の選手は消さない（在籍中でなくするだけ）ので、MVP が名簿にないのは、データかプログラムの誤り
        var harness = HarnessWithSchedule();
        harness.Players.Items.Add(Make.PlayerOf(7, Position.Forward));
        (await harness.SaveMatchReview().ExecuteAsync(ReviewCommand(1, [Make.AppearanceOf(7)], [Make.FinalOf(7, 7.0m)]), Ct)).ShouldSucceed();
        harness.Players.Items.Clear();

        await Should.ThrowAsync<InvalidOperationException>(() => harness.ListMatches().ExecuteAsync(_season2025.Value, Ct));
    }

    private static Harness HarnessWithSchedule()
    {
        var harness = new Harness();
        harness.SeedMatch(30, new DateTimeOffset(2024, 3, 1, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.OtherTeam, (1, 1), "2024");
        harness.SeedMatch(1, new DateTimeOffset(2025, 3, 1, 5, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.Opponent, (1, 0), "2025");
        harness.SeedMatch(2, new DateTimeOffset(2025, 4, 1, 5, 0, 0, TimeSpan.Zero), Harness.OtherTeam, Harness.Verdy, (2, 2), "2025");
        harness.SeedMatch(12, Harness.Kickoff.AddDays(7), Harness.Verdy, Harness.OtherTeam);
        harness.SeedMatch(10, Harness.Kickoff, Harness.Verdy, Harness.Opponent);
        harness.SeedMatch(20, Harness.Kickoff.AddDays(1), Harness.Opponent, Harness.OtherTeam);
        harness.SeedMatch(11, new DateTimeOffset(2026, 11, 28, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.Verdy, (0, 3));
        return harness;
    }

    // 2025年の試合1（ヴェルディ 1-0）のレビューを保存したあとの状態。選手7（FW、背番号7）と選手8（DF、背番号8）が90分出て、最終点はどちらも 6.5。
    // 最終点・得点・アシスト・出場時間が同じなので、背番号の小さい選手7が自動の MVP。そのあとに、背番号を選手7は9、選手8は3に変えた
    // （決め直すと、MVP は選手8になる）
    private static async Task<Harness> HarnessWithStaleReviewAsync()
    {
        var harness = HarnessWithSchedule();
        harness.Players.Items.AddRange([Make.PlayerOf(7, Position.Forward), Make.PlayerOf(8, Position.Defender)]);
        (await harness.SaveMatchReview().ExecuteAsync(ReviewCommand(1, [Make.AppearanceOf(7), Make.AppearanceOf(8)], [Make.FinalOf(7, 6.5m), Make.FinalOf(8, 6.5m)]), Ct))
            .ShouldSucceed();
        harness.Reviews.Items.Single().Mvp.ShouldBe(new MvpSelection(new PlayerId(7), IsManual: false));
        foreach (var (playerId, shirtNumber) in new[] { (7, 9), (8, 3) })
        {
            var player = harness.Players.Items.Single(p => p.Id.Value == playerId);
            player.Update(player.Name, ShirtNumber.Create(shirtNumber).ShouldSucceed(), player.Position);
        }

        return harness;
    }

    private static async Task SavePredictionAsync(Harness harness, int matchId, TeamOutcome choice, int verdyGoals, int opponentGoals) =>
        (await harness.SaveMyPrediction().ExecuteAsync(new SaveMyPredictionCommand(new MatchId(matchId), choice, verdyGoals, opponentGoals, null, null, null), Ct))
            .ShouldSucceed();

    private static SaveMatchReviewCommand ReviewCommand(
        int matchId,
        IReadOnlyList<AppearanceInput> appearances,
        IReadOnlyList<FinalRatingInput> finals,
        string? memo = null) =>
        new(new MatchId(matchId), appearances, finals, ManualMvp: null, Tags: [], memo, Stats: null);

    private static Season SeasonOf(string value) => Season.Create(value).ShouldSucceed();
}
