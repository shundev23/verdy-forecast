using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Tests.Fakes;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Tests.TestSupport;

/// <summary>
/// 予想とレーティングのテスト用の日程（2026-27 シーズン。値はすべて作り物）。
/// 11月21日: ヴェルディ 2-0 ほかのチーム。11月22日: 相手 1-1 チーム4。
/// 12月5日 05:00（Harness.Kickoff）: ヴェルディ 対 相手（ID 10、予定）。12月12日: ほかのチーム 対 ヴェルディ（ID 11、予定）。
/// モデルのバージョンは「v1」（係数の推定の締め切りは、2026年8月1日）。チーム4（ID 4）も、チームの一覧に入れる。
/// </summary>
internal static class ScheduleScenario
{
    public static readonly TeamId Team4 = new(4);
    public static readonly DateTimeOffset SeasonStart = new(2026, 8, 1, 5, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset FirstResultKickoff = new(2026, 11, 21, 5, 0, 0, TimeSpan.Zero);
    public static readonly MatchId NextMatchId = new(10);
    public static readonly MatchId FollowingMatchId = new(11);

    public static Harness Create()
    {
        var harness = new Harness();
        Seed(harness);
        return harness;
    }

    public static void Seed(Harness harness)
    {
        harness.Teams.Seed(Team.Create(Make.NameOf("チーム4")).WithId(Team4.Value), new ExternalId("test-source", "team-4"));
        harness.SeedMatch(1, FirstResultKickoff, Harness.Verdy, Harness.OtherTeam, (2, 0));
        harness.SeedMatch(2, new DateTimeOffset(2026, 11, 22, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Team4, (1, 1));
        harness.SeedMatch(NextMatchId.Value, Harness.Kickoff, Harness.Verdy, Harness.Opponent);
        harness.SeedMatch(FollowingMatchId.Value, Harness.Kickoff.AddDays(7), Harness.OtherTeam, Harness.Verdy);
        harness.ModelVersions.Items.Add(Make.ModelVersionOf("v1", SeasonStart));
    }

    /// <summary>
    /// 日程の誤り: 前のシーズン（2025-26）の試合が、2026-27 シーズンの開幕（11月21日）より後にある。
    /// Elo をキックオフの順に計算できないので、計算は失敗する。
    /// </summary>
    public static void AddOutOfOrderPreviousSeason(Harness harness)
    {
        harness.SeedMatch(20, new DateTimeOffset(2026, 2, 1, 5, 0, 0, TimeSpan.Zero), Harness.Verdy, Harness.Opponent, (1, 0), season: "2025-26");
        harness.SeedMatch(21, new DateTimeOffset(2026, 11, 25, 5, 0, 0, TimeSpan.Zero), Harness.Opponent, Harness.Verdy, (0, 0), season: "2025-26");
    }
}
