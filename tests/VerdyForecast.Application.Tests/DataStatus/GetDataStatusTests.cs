using VerdyForecast.Application.Common;
using VerdyForecast.Application.DataStatus;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Tests.TestSupport;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Tests.DataStatus;

/// <summary>
/// 画面 S7 のデータの状況。取得元の名前は「test-source」（Harness の設定）。時計は、Harness のキックオフ（2026年12月5日 05:00 UTC）の
/// 1日前から始まる。
/// </summary>
public class GetDataStatusTests
{
    private const string Source = "test-source";

    private static readonly DateTimeOffset _now = Harness.Kickoff.AddDays(-1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NothingYet_ReturnsEmptyStatus()
    {
        // 一度も取得を試していない（本番を始めたとき）。チームは取り込みで足すので、ヴェルディのチームもまだない。
        // 失敗にせず、空の状況を返す（まだ試合がないので、設定の誤りとも言わない）
        var harness = new Harness(registerVerdy: false);

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        view.Source.ShouldBe(Source);
        view.LastSuccessAt.ShouldBeNull();
        view.LastAttemptAt.ShouldBeNull();
        view.LastAttemptErrorCode.ShouldBeNull();
        view.DailyUsage.ShouldBeEmpty();
        view.UnfinishedMatches.ShouldBeEmpty();
        view.VerdyTeamMissing.ShouldBeFalse();
    }

    [Fact]
    public async Task Execute_LastAttemptFailed_ReturnsLastSuccessAndFailure()
    {
        // 3時間前に取れて、1時間前は取得元に届かなかった（記録は、試した日時の順ではなく足した）
        var harness = new Harness();
        harness.FetchLog.Attempts.AddRange([
            new FetchAttempt(Source, _now.AddHours(-1), "source.unavailable"),
            new FetchAttempt(Source, _now.AddHours(-3), ErrorCode: null),
            new FetchAttempt(Source, _now.AddHours(-5), "source.dailyLimitReached"),
        ]);

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        view.LastSuccessAt.ShouldBe(_now.AddHours(-3));
        view.LastAttemptAt.ShouldBe(_now.AddHours(-1));
        view.LastAttemptErrorCode.ShouldBe("source.unavailable");
    }

    [Fact]
    public async Task Execute_LastAttemptSucceeded_HasNoErrorCode()
    {
        var harness = new Harness();
        harness.FetchLog.Attempts.AddRange([
            new FetchAttempt(Source, _now.AddHours(-3), "source.unavailable"),
            new FetchAttempt(Source, _now.AddHours(-1), ErrorCode: null),
        ]);

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        (view.LastSuccessAt, view.LastAttemptAt, view.LastAttemptErrorCode).ShouldBe((_now.AddHours(-1), _now.AddHours(-1), (string?)null));
    }

    [Fact]
    public async Task Execute_OtherSourceAttempts_AreIgnored()
    {
        // 設定の取得元の記録だけを見る（取得元を差し替えたあとの、前の取得元の記録は数えない）
        var harness = new Harness();
        harness.FetchLog.Attempts.AddRange([
            new FetchAttempt("old-source", _now.AddHours(-1), ErrorCode: null),
            new FetchAttempt(Source, _now.AddHours(-2), "source.unavailable"),
        ]);

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        (view.LastSuccessAt, view.LastAttemptAt).ShouldBe(((DateTimeOffset?)null, _now.AddHours(-2)));
    }

    [Fact]
    public async Task Execute_DailyUsage_ReturnsRecentDaysOfConfiguredSource()
    {
        // 取得元の1日ごとの回数（日の区切りは取得元の数え方。ここでは UTC の0時）。31日分を、設定の取得元の名前で頼む
        var harness = new Harness();
        var today = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
        harness.Usage.Days.AddRange([
            new DailyUsage(today, 12, 100),
            new DailyUsage(today.AddDays(-2), 100, 100),
            new DailyUsage(today.AddDays(-1), 37, 100),
        ]);

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        view.DailyUsage.ShouldBe([
            new DailyUsage(today.AddDays(-2), 100, 100),
            new DailyUsage(today.AddDays(-1), 37, 100),
            new DailyUsage(today, 12, 100),
        ]);
        harness.Usage.Requests.ShouldBe([(Source, GetDataStatus.UsageDays)]);
        GetDataStatus.UsageDays.ShouldBe(31);
    }

    [Fact]
    public async Task Execute_UnfinishedMatches_ListsMatchesPastKickoffThatAreNotFinished()
    {
        // ヴェルディの試合に限らない。終わった試合と、キックオフがまだ先の試合は出さない（延期中でも、延期する前のキックオフがまだ先なら出さない）
        var harness = new Harness();
        harness.SeedMatch(1, _now.AddDays(-3), Harness.Verdy, Harness.Opponent, (1, 0));
        harness.SeedMatch(2, _now.AddHours(-2), Harness.Opponent, Harness.OtherTeam);
        harness.SeedMatch(3, _now.AddDays(2), Harness.Verdy, Harness.OtherTeam);
        harness.SeedMatch(4, _now.AddDays(-2), Harness.OtherTeam, Harness.Verdy).Postpone().ShouldSucceed();
        harness.SeedMatch(5, _now.AddHours(-30), Harness.Verdy, Harness.Opponent, season: "2026").Suspend().ShouldSucceed();
        harness.SeedMatch(6, _now.AddDays(3), Harness.Opponent, Harness.Verdy).Postpone().ShouldSucceed();

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        view.UnfinishedMatches.ShouldBe([
            new UnfinishedMatch(new MatchId(4), SeasonOf("2026-27"), _now.AddDays(-2), MatchStatus.Postponed, false,
                Harness.OtherTeam, Make.NameOf("ほかのチーム"), Harness.Verdy, Make.NameOf("ヴェルディ")),
            new UnfinishedMatch(new MatchId(5), SeasonOf("2026"), _now.AddHours(-30), MatchStatus.Postponed, true,
                Harness.Verdy, Make.NameOf("ヴェルディ"), Harness.Opponent, Make.NameOf("相手のチーム")),
            new UnfinishedMatch(new MatchId(2), SeasonOf("2026-27"), _now.AddHours(-2), MatchStatus.Scheduled, false,
                Harness.Opponent, Make.NameOf("相手のチーム"), Harness.OtherTeam, Make.NameOf("ほかのチーム")),
        ]);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task Execute_AroundKickoff_ListsMatchFromKickoff(int ticksFromNow, bool listed)
    {
        // キックオフちょうどから、始まった試合として数える（予想のロックと同じ境目）
        var harness = new Harness();
        harness.SeedMatch(1, _now.AddTicks(ticksFromNow), Harness.Verdy, Harness.Opponent);

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        view.UnfinishedMatches.Count.ShouldBe(listed ? 1 : 0);
    }

    [Fact]
    public async Task Execute_UnfinishedMatchesAtSameKickoff_AreInMatchIdOrder()
    {
        var harness = new Harness();
        harness.SeedMatch(9, _now.AddHours(-2), Harness.Verdy, Harness.Opponent);
        harness.SeedMatch(7, _now.AddHours(-2), Harness.OtherTeam, Harness.Opponent);
        harness.SeedMatch(8, _now.AddHours(-3), Harness.OtherTeam, Harness.Verdy);

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        view.UnfinishedMatches.Select(m => m.MatchId.Value).ShouldBe([8, 7, 9]);
    }

    [Fact]
    public async Task Execute_MatchesWithoutVerdyTeam_ReportsMissingTeamWithoutFailing()
    {
        // 試合があるのにヴェルディのチームがない（設定の誤り）。失敗にせず、データの状況の1つとして返す。
        // このとき画面 S1 の取得は失敗するので、S7 で原因を確かめられるように、同じときに立つことを確かめる
        var harness = new Harness(registerVerdy: false);
        harness.SeedMatch(30, _now.AddDays(-30), Harness.Opponent, Harness.OtherTeam, (1, 1), "2024");
        harness.FetchLog.Attempts.Add(new FetchAttempt(Source, _now.AddHours(-1), ErrorCode: null));

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        view.VerdyTeamMissing.ShouldBeTrue();
        view.LastSuccessAt.ShouldBe(_now.AddHours(-1));
        (await harness.GetNextMatch().ExecuteAsync(Ct)).ShouldFailWith(ApplicationErrors.VerdyNotRegistered);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    public async Task Execute_VerdyTeamMissing_OnlyWhenMatchesExistWithoutVerdyTeam(bool verdyRegistered, bool matchesExist, bool missing)
    {
        var harness = new Harness(registerVerdy: verdyRegistered);
        if (matchesExist)
        {
            harness.SeedMatch(30, _now.AddDays(-30), Harness.Opponent, Harness.OtherTeam, (1, 1), "2024");
        }

        var view = await harness.GetDataStatus().ExecuteAsync(Ct);

        view.VerdyTeamMissing.ShouldBe(missing);
    }

    [Fact]
    public async Task Execute_WritesNothing()
    {
        // 取得を試した記録は、すぐに保存されるポートなので、保存の回数では書き込みに気づけない。記録を足していないことも確かめる
        var harness = new Harness();
        harness.FetchLog.Attempts.Add(new FetchAttempt(Source, _now.AddHours(-1), "source.unavailable"));
        harness.SeedMatch(2, _now.AddHours(-2), Harness.Opponent, Harness.OtherTeam);

        await harness.GetDataStatus().ExecuteAsync(Ct);

        harness.Calls.ShouldBeEmpty();
        harness.FetchLog.Attempts.Count.ShouldBe(1);
        harness.Database.SaveCount.ShouldBe(0);
        harness.Database.UnsavedChanges.ShouldBe(0);
    }

    [Fact]
    public async Task Execute_TeamOfUnfinishedMatchMissing_Throws()
    {
        // 試合のチームは、チームの表にある（DB の外部キー）。ないのはデータかプログラムの誤りなので、例外にする
        var harness = new Harness();
        harness.SeedMatch(2, _now.AddHours(-2), Harness.Opponent, Harness.OtherTeam);
        harness.Teams.Items.RemoveAll(t => t.Id == Harness.OtherTeam);

        await Should.ThrowAsync<InvalidOperationException>(() => harness.GetDataStatus().ExecuteAsync(Ct));
    }

    private static Season SeasonOf(string value) => Season.Create(value).ShouldSucceed();
}
