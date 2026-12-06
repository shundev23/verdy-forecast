using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>
/// 結合テストの作り物のデータ。同じクラスのテストは同じ DB を使い、D9 の最初のリスト（タグ16行）と一意の索引（在籍中の背番号、タグの種類と名前）が
/// あるので、取得元の名前とタグの名前はテストごとに新しいものを使い、在籍中の選手の背番号は <see cref="TestDatabase.NextShirtNumber"/> で取る
/// （testing.md）。名簿とタグの全件の数は、期待値にしない。
/// </summary>
internal static class TestData
{
    /// <summary>キックオフ（2026年12月5日 05:00 UTC。100ns の端数つき）。</summary>
    public static readonly DateTimeOffset Kickoff = new DateTimeOffset(2026, 12, 5, 5, 0, 0, TimeSpan.Zero).AddTicks(1234567);

    /// <summary>キックオフより前の時刻（予想を入れられる。100ns の端数つき）。</summary>
    public static readonly DateTimeOffset BeforeKickoff = Kickoff.AddDays(-3).AddTicks(7654321);

    public static readonly Season Season = Season.Create("2026-27").Value;

    /// <summary>テストごとの取得元の名前（同じクラスのテストが同じ DB を使っても、ぶつからないように）。</summary>
    public static string NewSource() => "test-" + Guid.NewGuid().ToString("N")[..12];

    /// <summary>テストごとの戦術タグの名前（種類と名前の一意の索引に、ほかのテストのタグと D9 のタグがぶつからないように）。</summary>
    public static Name NewTagName() => NameOf("タグ-" + Guid.NewGuid().ToString("N")[..12]);

    public static Name NameOf(string value) => Name.Create(value).Value;

    public static Match ScheduledMatch(TeamId home, TeamId away, DateTimeOffset? kickoff = null) =>
        Match.Schedule(Season, KickoffTime.From(kickoff ?? Kickoff), home, away).Value;

    /// <summary>新しいスコープでチームを足して保存し、ID を返す。</summary>
    public static async Task<TeamId> SaveTeamAsync(TestDatabase database, string name, ExternalId externalId)
    {
        await using var scope = database.CreateScope();
        var team = Team.Create(NameOf(name));
        await scope.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(team, externalId, TestContext.Current.CancellationToken);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken);
        return team.Id;
    }

    /// <summary>新しいスコープで、2つのチームと、その予定の試合（キックオフは <see cref="Kickoff"/>）を足して保存する。ホームをヴェルディとして使う。</summary>
    public static async Task<(MatchId MatchId, TeamId Verdy)> SaveScheduledMatchAsync(TestDatabase database)
    {
        var source = NewSource();
        var verdy = await SaveTeamAsync(database, "ヴェルディ", new ExternalId(source, "verdy"));
        var opponent = await SaveTeamAsync(database, "相手", new ExternalId(source, "opponent"));
        await using var scope = database.CreateScope();
        var match = ScheduledMatch(verdy, opponent);
        await scope.ServiceProvider.GetRequiredService<IMatchRepository>()
            .AddAsync(match, new ExternalId(source, "match"), TestContext.Current.CancellationToken);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken);
        return (match.Id, verdy);
    }
}
