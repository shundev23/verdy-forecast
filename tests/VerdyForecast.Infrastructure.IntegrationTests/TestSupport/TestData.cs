using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>結合テストの作り物のデータ（チームと試合）。取得元の名前は、テストごとに新しいものを使う。</summary>
internal static class TestData
{
    /// <summary>キックオフ（2026年12月5日 05:00 UTC。100ns の端数つき）。</summary>
    public static readonly DateTimeOffset Kickoff = new DateTimeOffset(2026, 12, 5, 5, 0, 0, TimeSpan.Zero).AddTicks(1234567);

    public static readonly Season Season = Season.Create("2026-27").Value;

    /// <summary>テストごとの取得元の名前（同じクラスのテストが同じ DB を使っても、ぶつからないように）。</summary>
    public static string NewSource() => "test-" + Guid.NewGuid().ToString("N")[..12];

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
}
