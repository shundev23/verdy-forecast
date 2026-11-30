using VerdyForecast.Application.Common;
using VerdyForecast.Application.Home;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Tests.Home;

/// <summary>
/// 画面 S1 の次の試合。日程は ScheduleScenario（指定がなければ）。時計は、次の試合（ID 10）のキックオフの1日前から始まる。
/// </summary>
public class GetNextMatchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- 次の試合 ----

    [Fact]
    public async Task Execute_ReturnsNextMatchAndOpponent()
    {
        var harness = ScheduleScenario.Create();

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        view.MatchId.ShouldBe(ScheduleScenario.NextMatchId);
        view.Kickoff.ShouldBe(Harness.Kickoff);
        view.Season.ShouldBe(Season.Create("2026-27").ShouldSucceed());
        view.VerdySide.ShouldBe(Side.Home);
        view.OpponentId.ShouldBe(Harness.Opponent);
        view.OpponentName.ShouldBe(Make.NameOf("相手のチーム"));
        view.IsOpenForPredictions.ShouldBeTrue();
        view.MyPrediction.ShouldBeNull();
    }

    [Fact]
    public async Task Execute_OneSecondBeforeKickoff_DecidesNextMatchAndLockAtSameInstant()
    {
        // 時計は読むたびに1秒進む。次の試合と、予想を入れられるかを、1回読んだ同じ時刻で決める
        // （読み直すと、キックオフの瞬間に「次の試合なのにロック」と返してしまうため）
        var harness = ScheduleScenario.Create();
        harness.SetClockToKickoff(-1);
        harness.Clock.AutoAdvanceAmount = TimeSpan.FromSeconds(1);

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        (view.MatchId, view.IsOpenForPredictions).ShouldBe((ScheduleScenario.NextMatchId, true));
    }

    [Fact]
    public async Task Execute_SuspendedAndRescheduledMatch_IsNextMatchButLocked()
    {
        // 始まってから中断して、日時を3日後に決め直した試合（ID 10）。ヴェルディの次の試合だが、予想はロックしたまま（3-2c）
        var harness = ScheduleScenario.Create();
        var match = harness.Matches.Items.Single(m => m.Id == ScheduleScenario.NextMatchId);
        match.Suspend().ShouldSucceed();
        match.Reschedule(KickoffTime.From(Harness.Kickoff.AddDays(3))).ShouldSucceed();

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        (view.MatchId, view.Kickoff, view.IsOpenForPredictions).ShouldBe((ScheduleScenario.NextMatchId, Harness.Kickoff.AddDays(3), false));
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 11)]
    [InlineData(1, 11)]
    public async Task Execute_AroundKickoff_NextMatchMovesOnAtKickoff(int secondsFromKickoff, int expectedMatchId)
    {
        // キックオフちょうどの試合は、もう次の試合ではない（予想のロックと同じ境目）
        var harness = ScheduleScenario.Create();
        harness.SetClockToKickoff(secondsFromKickoff);

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        view.MatchId.ShouldBe(new MatchId(expectedMatchId));
    }

    [Fact]
    public async Task Execute_VerdyAway_ReturnsHomeTeamAsOpponent()
    {
        // ID 11 は、ほかのチーム 対 ヴェルディ
        var harness = ScheduleScenario.Create();
        harness.SetClockToKickoff(1);

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        view.VerdySide.ShouldBe(Side.Away);
        view.OpponentId.ShouldBe(Harness.OtherTeam);
        view.OpponentName.ShouldBe(Make.NameOf("ほかのチーム"));
    }

    [Fact]
    public async Task Execute_NoMatchesYet_ReturnsNull()
    {
        // まだ何も取り込んでいない
        var harness = new Harness(registerVerdy: false);

        (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldBeNull();
    }

    [Fact]
    public async Task Execute_NoUpcomingMatch_ReturnsNull()
    {
        // シーズンオフ（どの試合も、キックオフを過ぎた）
        var harness = ScheduleScenario.Create();
        harness.Clock.SetUtcNow(Harness.Kickoff.AddDays(30));

        (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldBeNull();
    }

    [Fact]
    public async Task Execute_VerdyNotRegisteredWithMatches_Fails()
    {
        var harness = new Harness(registerVerdy: false);
        ScheduleScenario.Seed(harness);

        (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
    }

    [Fact]
    public async Task Execute_TeamOfMatchMissing_Throws()
    {
        // 試合のチームは、チームの表にある（DB の外部キー）。ないのはデータかプログラムの誤りなので、例外にする。
        // チーム4は、相手の直近の試合（ID 2）の相手
        var harness = ScheduleScenario.Create();
        harness.Teams.Items.RemoveAll(t => t.Id == ScheduleScenario.Team4);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.GetNextMatch().ExecuteAsync(Ct));
    }

    // ---- 自分の予想の要約 ----

    [Fact]
    public async Task Execute_PredictionEntered_ReturnsSummary()
    {
        var harness = ScheduleScenario.Create();
        await SavePredictionAsync(harness, TeamOutcome.Draw, 1, 1);

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        var summary = view.MyPrediction.ShouldNotBeNull();
        summary.Choice.ShouldBe(TeamOutcome.Draw);
        summary.PredictedScore.ShouldBe(Make.TeamScoreOf(1, 1));
        summary.ModelRevealed.ShouldBeFalse();
    }

    [Fact]
    public async Task Execute_ModelAlreadyRevealed_SaysSoButDoesNotCreateOrSaveForecast()
    {
        // 見せたあとでも、取得では予想を作らず、保存もしない（予想を作れるバージョンはあるが、予想はまだない）
        var harness = ScheduleScenario.Create();
        await SavePredictionAsync(harness, TeamOutcome.Win, 2, 1);
        harness.Predictions.Items.Single().RecordModelRevealed(harness.Clock);
        harness.ResetSaveCount();

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        view.MyPrediction.ShouldNotBeNull().ModelRevealed.ShouldBeTrue();
        harness.Forecasts.Items.ShouldBeEmpty();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_WritesNothingAndDoesNotRevealModel()
    {
        // 予想を入れて、モデルの予想もあるときでも、読むだけで、見せたことにはしない（脅威モデルの T11）
        var harness = ScheduleScenario.Create();
        await SavePredictionAsync(harness, TeamOutcome.Win, 2, 1);
        (await harness.UpdateForecast().ExecuteAsync(Ct)).ShouldSucceed();
        harness.ResetSaveCount();

        (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed();

        var prediction = harness.Predictions.Items.Single();
        prediction.ModelRevealedAt.ShouldBeNull();
        prediction.SnapshotAtModelReveal.ShouldBeNull();
        harness.Forecasts.Items.ShouldHaveSingleItem();
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    // ---- 直近の試合 ----

    [Fact]
    public async Task Execute_RecentMatches_NewestFirstFromEachTeamsViewAcrossSeasons()
    {
        // 前のシーズン（2025-26）の 相手 3-1 ヴェルディ（ID 30）も入る。シーズンと日時を付けて返す
        var harness = ScheduleScenario.Create();
        var lastSeason = new DateTimeOffset(2026, 3, 1, 5, 0, 0, TimeSpan.Zero);
        harness.SeedMatch(30, lastSeason, Harness.Opponent, Harness.Verdy, (3, 1), season: "2025-26");

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        view.VerdyRecentMatches.ShouldBe(
        [
            Row(1, ScheduleScenario.FirstResultKickoff, "2026-27", Side.Home, Harness.OtherTeam, "ほかのチーム", 2, 0),
            Row(30, lastSeason, "2025-26", Side.Away, Harness.Opponent, "相手のチーム", 1, 3),
        ]);
        view.VerdyRecentMatches[1].Outcome.ShouldBe(TeamOutcome.Loss);

        // 相手から見た向き（ID 30 は相手のホームで 3-1 の勝ち）
        view.OpponentRecentMatches.ShouldBe(
        [
            Row(2, new DateTimeOffset(2026, 11, 22, 5, 0, 0, TimeSpan.Zero), "2026-27", Side.Home, ScheduleScenario.Team4, "チーム4", 1, 1),
            Row(30, lastSeason, "2025-26", Side.Home, Harness.Verdy, "ヴェルディ", 3, 1),
        ]);
        view.OpponentRecentMatches[1].Outcome.ShouldBe(TeamOutcome.Win);
    }

    [Fact]
    public async Task Execute_RecentMatches_AtMostFiveNewest()
    {
        var harness = ScheduleScenario.Create();
        for (var i = 0; i < 6; i++)
        {
            // 11月1日〜6日に、ヴェルディ 1-0 チーム4（ID 40〜45）
            harness.SeedMatch(40 + i, new DateTimeOffset(2026, 11, 1 + i, 5, 0, 0, TimeSpan.Zero), Harness.Verdy, ScheduleScenario.Team4, (1, 0));
        }

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        view.VerdyRecentMatches.Select(r => r.MatchId.Value).ShouldBe([1, 45, 44, 43, 42]);
    }

    [Fact]
    public async Task Execute_RecentMatches_OnlyFinishedMatches()
    {
        // キックオフを過ぎても、結果がまだの試合と延期中の試合は入れない
        var harness = ScheduleScenario.Create();
        harness.SeedMatch(50, new DateTimeOffset(2026, 11, 28, 5, 0, 0, TimeSpan.Zero), Harness.Verdy, ScheduleScenario.Team4);
        harness.SeedMatch(51, new DateTimeOffset(2026, 11, 29, 5, 0, 0, TimeSpan.Zero), ScheduleScenario.Team4, Harness.Verdy)
            .Postpone().ShouldSucceed();

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        view.VerdyRecentMatches.Select(r => r.MatchId.Value).ShouldBe([1]);
    }

    [Fact]
    public async Task Execute_RecentMatches_SameKickoff_LargerIdFirst()
    {
        // 並びが毎回同じになるように（データの誤りで、同じ日時の試合があっても）
        var harness = ScheduleScenario.Create();
        harness.SeedMatch(61, ScheduleScenario.FirstResultKickoff, ScheduleScenario.Team4, Harness.Verdy, (0, 0));

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        view.VerdyRecentMatches.Select(r => r.MatchId.Value).ShouldBe([61, 1]);
    }

    // ---- 相手との対戦成績 ----

    [Fact]
    public async Task Execute_HeadToHead_CountsFromVerdysViewAcrossVenuesAndSeasons()
    {
        // ヴェルディから見て、勝ち3（ID 32、34 はアウェイ、35）、引き分け1（ID 31、前の前のシーズン）、負け2（ID 30 はアウェイ、36）。
        // 数を別々にして、勝ち・分け・負けを取り違えたら分かるようにする。
        // 次の試合（ID 10）はまだなので入れない。相手とほかのチームの試合（ID 33）も入れない
        var harness = ScheduleScenario.Create();
        var kickoff30 = new DateTimeOffset(2026, 3, 1, 5, 0, 0, TimeSpan.Zero);
        var kickoff31 = new DateTimeOffset(2024, 10, 5, 5, 0, 0, TimeSpan.Zero);
        var kickoff32 = new DateTimeOffset(2026, 10, 3, 5, 0, 0, TimeSpan.Zero);
        var kickoff34 = new DateTimeOffset(2026, 9, 5, 5, 0, 0, TimeSpan.Zero);
        var kickoff35 = new DateTimeOffset(2026, 11, 14, 5, 0, 0, TimeSpan.Zero);
        var kickoff36 = new DateTimeOffset(2026, 4, 11, 5, 0, 0, TimeSpan.Zero);
        harness.SeedMatch(30, kickoff30, Harness.Opponent, Harness.Verdy, (3, 1), season: "2025-26");
        harness.SeedMatch(31, kickoff31, Harness.Verdy, Harness.Opponent, (2, 2), season: "2024-25");
        harness.SeedMatch(32, kickoff32, Harness.Verdy, Harness.Opponent, (1, 0));
        harness.SeedMatch(33, kickoff32.AddDays(1), Harness.Opponent, Harness.OtherTeam, (4, 0));
        harness.SeedMatch(34, kickoff34, Harness.Opponent, Harness.Verdy, (0, 2));
        harness.SeedMatch(35, kickoff35, Harness.Verdy, Harness.Opponent, (3, 1));
        harness.SeedMatch(36, kickoff36, Harness.Verdy, Harness.Opponent, (0, 1), season: "2025-26");

        var view = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull();

        var headToHead = view.HeadToHead;
        headToHead.Wins.ShouldBe(3);
        headToHead.Draws.ShouldBe(1);
        headToHead.Losses.ShouldBe(2);
        headToHead.GoalsFor.ShouldBe(9);
        headToHead.GoalsAgainst.ShouldBe(7);
        headToHead.Matches.ShouldBe(
        [
            Row(35, kickoff35, "2026-27", Side.Home, Harness.Opponent, "相手のチーム", 3, 1),
            Row(32, kickoff32, "2026-27", Side.Home, Harness.Opponent, "相手のチーム", 1, 0),
            Row(34, kickoff34, "2026-27", Side.Away, Harness.Opponent, "相手のチーム", 2, 0),
            Row(36, kickoff36, "2025-26", Side.Home, Harness.Opponent, "相手のチーム", 0, 1),
            Row(30, kickoff30, "2025-26", Side.Away, Harness.Opponent, "相手のチーム", 1, 3),
            Row(31, kickoff31, "2024-25", Side.Home, Harness.Opponent, "相手のチーム", 2, 2),
        ]);
    }

    [Fact]
    public async Task Execute_HeadToHead_NoMeetings_IsEmpty()
    {
        var harness = ScheduleScenario.Create();

        var headToHead = (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldSucceed().ShouldNotBeNull().HeadToHead;

        (headToHead.Wins, headToHead.Draws, headToHead.Losses, headToHead.GoalsFor, headToHead.GoalsAgainst).ShouldBe((0, 0, 0, 0, 0));
        headToHead.Matches.ShouldBeEmpty();
    }

    // ---- テスト用の補助 ----

    private static async Task SavePredictionAsync(Harness harness, TeamOutcome choice, int verdyGoals, int opponentGoals)
    {
        var command = new SaveMyPredictionCommand(ScheduleScenario.NextMatchId, choice, verdyGoals, opponentGoals, null, null, null);
        (await harness.SaveMyPrediction().ExecuteAsync(command, Ct)).ShouldSucceed();
    }

    private static PastMatchRow Row(
        int matchId,
        DateTimeOffset kickoff,
        string season,
        Side side,
        TeamId opponentId,
        string opponentName,
        int goalsFor,
        int goalsAgainst) =>
        new(
            new MatchId(matchId),
            kickoff,
            Season.Create(season).ShouldSucceed(),
            side,
            opponentId,
            Make.NameOf(opponentName),
            Make.TeamScoreOf(goalsFor, goalsAgainst));
}
