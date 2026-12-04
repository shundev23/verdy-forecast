using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>1回のユースケースの書き込みが、1つのトランザクションで保存されるか（IUnitOfWork のポートの約束）。</summary>
public class UnitOfWorkTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveFails_NothingFromThatSaveRemains()
    {
        // 正しいチームと、存在しないチームの試合を、1回で保存する。外部キーで断られ、正しいチームも残らない
        var source = TestData.NewSource();
        var teamId = new ExternalId(source, "team-1");
        await using (var scope = database.CreateScope())
        {
            var team = Team.Create(TestData.NameOf("チーム1"));
            await scope.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(team, teamId, Ct);
            var missingTeam = new TeamId(int.MaxValue);
            await scope.ServiceProvider.GetRequiredService<IMatchRepository>()
                .AddAsync(TestData.ScheduledMatch(team.Id, missingTeam), new ExternalId(source, "match-1"), Ct);

            await Should.ThrowAsync<DbUpdateException>(() => scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));
        }

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<ITeamRepository>().FindByExternalIdAsync(teamId, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task SameExternalIdFromTwoScopes_SecondSaveFailsAndKeepsNothing()
    {
        // 取り込みが同時に動いたとき: どちらも「まだない」と見て足す。あとの保存は、取得元の ID の一意で断られ、同じ保存のほかの変更も残らない
        var source = TestData.NewSource();
        var shared = new ExternalId(source, "team-shared");
        var onlyInSecond = new ExternalId(source, "team-second-only");
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        var firstTeams = first.ServiceProvider.GetRequiredService<ITeamRepository>();
        var secondTeams = second.ServiceProvider.GetRequiredService<ITeamRepository>();
        (await firstTeams.FindByExternalIdAsync(shared, Ct)).ShouldBeNull();
        (await secondTeams.FindByExternalIdAsync(shared, Ct)).ShouldBeNull();
        var winner = Team.Create(TestData.NameOf("先のチーム"));
        await firstTeams.AddAsync(winner, shared, Ct);
        await secondTeams.AddAsync(Team.Create(TestData.NameOf("あとのチーム")), shared, Ct);
        await secondTeams.AddAsync(Team.Create(TestData.NameOf("あとだけのチーム")), onlyInSecond, Ct);

        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        await Should.ThrowAsync<DbUpdateException>(() => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        await using var other = database.CreateScope();
        var teams = other.ServiceProvider.GetRequiredService<ITeamRepository>();
        (await teams.FindByExternalIdAsync(shared, Ct)).ShouldNotBeNull().Id.ShouldBe(winner.Id);
        (await teams.FindByExternalIdAsync(onlyInSecond, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task SameMatchExternalIdFromTwoScopes_SecondSaveFails()
    {
        // 試合には、取得元の ID のほかに一意のものがない。同時に動いた取り込みで、同じ試合が2つできないこと（同じ保存のほかの変更が残らないことは、チームで確かめている）
        var source = TestData.NewSource();
        var home = await TestData.SaveTeamAsync(database, "ホーム", new ExternalId(source, "home"));
        var away = await TestData.SaveTeamAsync(database, "アウェイ", new ExternalId(source, "away"));
        var shared = new ExternalId(source, "match-shared");
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        var winner = TestData.ScheduledMatch(home, away);
        await first.ServiceProvider.GetRequiredService<IMatchRepository>().AddAsync(winner, shared, Ct);
        await second.ServiceProvider.GetRequiredService<IMatchRepository>().AddAsync(TestData.ScheduledMatch(home, away), shared, Ct);

        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        await Should.ThrowAsync<DbUpdateException>(() => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<IMatchRepository>().FindByExternalIdAsync(shared, Ct)).ShouldNotBeNull().Id.ShouldBe(winner.Id);
    }
}
