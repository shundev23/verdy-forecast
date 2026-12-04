using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>チームのリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか。</summary>
public class TeamRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AddAsync_DecidesIdBeforeSave_AndSearchesReturnTheUnsavedTeam()
    {
        var externalId = new ExternalId(TestData.NewSource(), "team-1");
        await using var scope = database.CreateScope();
        var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
        var team = Team.Create(TestData.NameOf("チーム1"));

        await teams.AddAsync(team, externalId, Ct);

        team.Id.ShouldNotBe(default);
        (await teams.FindAsync(team.Id, Ct)).ShouldBeSameAs(team);
        (await teams.FindByExternalIdAsync(externalId, Ct)).ShouldBeSameAs(team);
        (await teams.ListAsync(Ct)).Count(t => ReferenceEquals(t, team)).ShouldBe(1);
    }

    [Fact]
    public async Task AddAsync_InTwoScopes_DecidesDifferentIds()
    {
        var source = TestData.NewSource();
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        var teamInFirst = Team.Create(TestData.NameOf("チーム1"));
        var teamInSecond = Team.Create(TestData.NameOf("チーム2"));

        await first.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(teamInFirst, new ExternalId(source, "team-1"), Ct);
        await second.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(teamInSecond, new ExternalId(source, "team-2"), Ct);

        teamInFirst.Id.ShouldNotBe(teamInSecond.Id);
    }

    [Fact]
    public async Task Saved_IsFoundFromAnotherScopeWithTheSameValues()
    {
        var externalId = new ExternalId(TestData.NewSource(), "team-1");
        var id = await TestData.SaveTeamAsync(database, "東京ヴェルディ", externalId);

        await using var scope = database.CreateScope();
        var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
        var found = (await teams.FindByExternalIdAsync(externalId, Ct)).ShouldNotBeNull();

        found.Id.ShouldBe(id);
        found.Name.ShouldBe(TestData.NameOf("東京ヴェルディ"));
        (await teams.FindAsync(id, Ct)).ShouldBeSameAs(found);
        (await teams.ListAsync(Ct)).Count(t => t.Id == id).ShouldBe(1);
    }

    [Fact]
    public async Task NotSaved_IsNotFoundFromAnotherScope()
    {
        var externalId = new ExternalId(TestData.NewSource(), "team-1");
        await using (var scope = database.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(Team.Create(TestData.NameOf("チーム1")), externalId, Ct);
        }

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<ITeamRepository>().FindByExternalIdAsync(externalId, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task LoadedTeamRenamed_IsSavedBySaveChanges()
    {
        var externalId = new ExternalId(TestData.NewSource(), "team-1");
        var id = await TestData.SaveTeamAsync(database, "前の名前", externalId);
        await using (var scope = database.CreateScope())
        {
            var team = (await scope.ServiceProvider.GetRequiredService<ITeamRepository>().FindAsync(id, Ct)).ShouldNotBeNull();
            team.Rename(TestData.NameOf("新しい名前"));
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<ITeamRepository>().FindAsync(id, Ct)).ShouldNotBeNull().Name.ShouldBe(TestData.NameOf("新しい名前"));
    }

    [Fact]
    public async Task AddExternalIdAsync_IsFoundBeforeAndAfterSave()
    {
        var source = TestData.NewSource();
        var id = await TestData.SaveTeamAsync(database, "チーム1", new ExternalId(source, "team-1"));
        var another = new ExternalId(TestData.NewSource(), "999");
        await using (var scope = database.CreateScope())
        {
            var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
            await teams.AddExternalIdAsync(id, another, Ct);

            (await teams.FindByExternalIdAsync(another, Ct)).ShouldNotBeNull().Id.ShouldBe(id);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<ITeamRepository>().FindByExternalIdAsync(another, Ct)).ShouldNotBeNull().Id.ShouldBe(id);
    }

    [Fact]
    public async Task ExternalIds_DifferingOnlyInCase_AreDifferentTeams()
    {
        // 取得元の ID は、大文字と小文字を区別して比べる（ExternalId のポートの約束。列の照合順序は BIN2）
        var source = TestData.NewSource();
        var upper = await TestData.SaveTeamAsync(database, "チームA", new ExternalId(source, "TEAM-A"));
        var lower = await TestData.SaveTeamAsync(database, "チームa", new ExternalId(source, "team-a"));

        await using var scope = database.CreateScope();
        var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
        upper.ShouldNotBe(lower);
        (await teams.FindByExternalIdAsync(new ExternalId(source, "TEAM-A"), Ct)).ShouldNotBeNull().Id.ShouldBe(upper);
        (await teams.FindByExternalIdAsync(new ExternalId(source, "team-a"), Ct)).ShouldNotBeNull().Id.ShouldBe(lower);
        (await teams.FindByExternalIdAsync(new ExternalId(source, "Team-A"), Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task ListAsync_InNewScope_ReturnsSavedTeamOnce()
    {
        // 本番は、ユースケースごとに新しいスコープ（追跡は空）。最初に一覧を読んでも、DB の行が入る
        var id = await TestData.SaveTeamAsync(database, "チーム1", new ExternalId(TestData.NewSource(), "team-1"));

        await using var scope = database.CreateScope();
        var all = await scope.ServiceProvider.GetRequiredService<ITeamRepository>().ListAsync(Ct);

        all.Count(t => t.Id == id).ShouldBe(1);
        all.Single(t => t.Id == id).Name.ShouldBe(TestData.NameOf("チーム1"));
    }

    [Fact]
    public async Task SameValueFromDifferentSources_AreDifferentTeams()
    {
        // 取得元を差し替えたとき（AddExternalIdAsync）に、値の重なる ID から別のチームを返さない（保存の前と後の両方）
        var first = new ExternalId(TestData.NewSource(), "1");
        var second = new ExternalId(TestData.NewSource(), "1");
        TeamId firstId;
        TeamId secondId;
        await using (var scope = database.CreateScope())
        {
            var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
            var firstTeam = Team.Create(TestData.NameOf("取得元1のチーム"));
            var secondTeam = Team.Create(TestData.NameOf("取得元2のチーム"));
            await teams.AddAsync(firstTeam, first, Ct);
            await teams.AddAsync(secondTeam, second, Ct);

            (await teams.FindByExternalIdAsync(first, Ct)).ShouldBeSameAs(firstTeam);
            (await teams.FindByExternalIdAsync(second, Ct)).ShouldBeSameAs(secondTeam);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
            (firstId, secondId) = (firstTeam.Id, secondTeam.Id);
        }

        await using var other = database.CreateScope();
        var reloaded = other.ServiceProvider.GetRequiredService<ITeamRepository>();
        (await reloaded.FindByExternalIdAsync(first, Ct)).ShouldNotBeNull().Id.ShouldBe(firstId);
        (await reloaded.FindByExternalIdAsync(second, Ct)).ShouldNotBeNull().Id.ShouldBe(secondId);
    }

    [Fact]
    public async Task ExternalIdAndNameAtMaxLength_AreSavedAndReadBack()
    {
        // 上限ちょうど: 取得元は50文字、取得元での値は100文字（4-3 は、ここまでの ID を通す）、名前は50文字
        var source = TestData.NewSource().PadRight(50, 's');
        var externalId = new ExternalId(source, new string('9', 100));
        var name = new string('長', 50);

        var id = await TestData.SaveTeamAsync(database, name, externalId);

        await using var scope = database.CreateScope();
        var found = (await scope.ServiceProvider.GetRequiredService<ITeamRepository>().FindByExternalIdAsync(externalId, Ct)).ShouldNotBeNull();
        (found.Id, found.Name).ShouldBe((id, TestData.NameOf(name)));
    }

    [Fact]
    public async Task AddAsync_TeamWithId_Throws()
    {
        var source = TestData.NewSource();
        var id = await TestData.SaveTeamAsync(database, "チーム1", new ExternalId(source, "team-1"));
        await using var scope = database.CreateScope();
        var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
        var saved = (await teams.FindAsync(id, Ct)).ShouldNotBeNull();

        (await Should.ThrowAsync<ArgumentException>(() => teams.AddAsync(saved, new ExternalId(source, "team-2"), Ct))).ParamName.ShouldBe("team");
    }
}
