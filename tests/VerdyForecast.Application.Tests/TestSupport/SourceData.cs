using VerdyForecast.Application.Ports;

namespace VerdyForecast.Application.Tests.TestSupport;

/// <summary>
/// 取得元から受け取る試合（作り物）の作り方。取得元の名前は Harness の設定と同じ「test-source」。
/// チームは Harness で登録済みのもの（取得元での ID と名前も Harness と同じ）と、まだ登録していない新しいチーム。
/// </summary>
internal static class SourceData
{
    public const string SourceName = "test-source";
    public const string Season = "2026-27";

    public static readonly ExternalTeam Verdy = new(Harness.VerdyExternalId, "ヴェルディ");
    public static readonly ExternalTeam Opponent = new(new ExternalId(SourceName, "team-opponent"), "相手のチーム");
    public static readonly ExternalTeam OtherTeam = new(new ExternalId(SourceName, "team-other"), "ほかのチーム");

    /// <summary>まだ登録していないチーム（取得元での ID は team-new-{n}、名前は「新しいチーム{n}」）。</summary>
    public static ExternalTeam NewTeam(int n) => new(new ExternalId(SourceName, "team-new-" + n), "新しいチーム" + n);

    /// <summary>取得元での試合の ID（match-{value}）。</summary>
    public static ExternalId MatchId(int value) => new(SourceName, "match-" + value);

    public static ExternalMatch Scheduled(int id, DateTimeOffset? kickoff, ExternalTeam home, ExternalTeam away, string season = Season) =>
        new(MatchId(id), season, kickoff, home, away, ExternalMatchStatus.Scheduled, null, null);

    public static ExternalMatch Finished(int id, DateTimeOffset? kickoff, ExternalTeam home, ExternalTeam away, int? homeGoals, int? awayGoals, string season = Season) =>
        new(MatchId(id), season, kickoff, home, away, ExternalMatchStatus.Finished, homeGoals, awayGoals);

    public static ExternalMatch WithStatus(int id, DateTimeOffset? kickoff, ExternalTeam home, ExternalTeam away, ExternalMatchStatus status) =>
        new(MatchId(id), Season, kickoff, home, away, status, null, null);
}
