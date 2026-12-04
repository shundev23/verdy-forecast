using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>試合のリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか。読み戻した値も、保存したときと同じか。</summary>
public class MatchRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AddAsync_WithUnsavedTeams_IsSavedTogetherInOneSave()
    {
        // 取り込みと同じく、新しいチームと、そのチームの試合を、同じユースケースで足して1回で保存する（ID は足したときに決まる）
        var source = TestData.NewSource();
        var matchId = new ExternalId(source, "match-1");
        Match match;
        await using (var scope = database.CreateScope())
        {
            var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
            var matches = scope.ServiceProvider.GetRequiredService<IMatchRepository>();
            var home = Team.Create(TestData.NameOf("ホーム"));
            var away = Team.Create(TestData.NameOf("アウェイ"));
            await teams.AddAsync(home, new ExternalId(source, "home"), Ct);
            await teams.AddAsync(away, new ExternalId(source, "away"), Ct);
            match = TestData.ScheduledMatch(home.Id, away.Id);

            await matches.AddAsync(match, matchId, Ct);

            match.Id.ShouldNotBe(default);
            (await matches.FindAsync(match.Id, Ct)).ShouldBeSameAs(match);
            (await matches.FindByExternalIdAsync(matchId, Ct)).ShouldBeSameAs(match);
            (await matches.ListAsync(Ct)).Count(m => ReferenceEquals(m, match)).ShouldBe(1);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var found = (await other.ServiceProvider.GetRequiredService<IMatchRepository>().FindByExternalIdAsync(matchId, Ct)).ShouldNotBeNull();
        found.Id.ShouldBe(match.Id);
        (found.HomeTeamId, found.AwayTeamId).ShouldBe((match.HomeTeamId, match.AwayTeamId));
    }

    [Fact]
    public async Task Saved_ReadsBackSameValues()
    {
        // キックオフは、100ns の端数まで、同じ時点に戻る
        var (home, away) = await SaveTwoTeamsAsync();
        var id = await SaveMatchAsync(TestData.ScheduledMatch(home, away));

        var found = await LoadAsync(id);

        found.Season.ShouldBe(TestData.Season);
        found.Kickoff.ShouldBe(KickoffTime.From(TestData.Kickoff));
        (found.HomeTeamId, found.AwayTeamId).ShouldBe((home, away));
        found.Status.ShouldBe(MatchStatus.Scheduled);
        found.Score.ShouldBeNull();
        found.WasSuspended.ShouldBeFalse();
    }

    [Fact]
    public async Task ResultAndCorrection_AreSavedAndReadBack()
    {
        var (home, away) = await SaveTwoTeamsAsync();
        var id = await SaveMatchAsync(TestData.ScheduledMatch(home, away));

        await ChangeAsync(id, m => m.RecordResult(Score.Create(2, 1).Value).IsSuccess.ShouldBeTrue());
        var finished = await LoadAsync(id);
        (finished.Status, finished.Score).ShouldBe((MatchStatus.Finished, Score.Create(2, 1).Value));

        // 取得元の訂正（終わった試合のスコアを記録し直す）
        await ChangeAsync(id, m => m.RecordResult(Score.Create(0, 0).Value).IsSuccess.ShouldBeTrue());
        (await LoadAsync(id)).Score.ShouldBe(Score.Create(0, 0).Value);
    }

    [Fact]
    public async Task SuspendedAndRescheduled_KeepsSuspendedMark()
    {
        var (home, away) = await SaveTwoTeamsAsync();
        var id = await SaveMatchAsync(TestData.ScheduledMatch(home, away));

        await ChangeAsync(id, m => m.Suspend().IsSuccess.ShouldBeTrue());
        var suspended = await LoadAsync(id);
        (suspended.Status, suspended.WasSuspended).ShouldBe((MatchStatus.Postponed, true));

        await ChangeAsync(id, m => m.Reschedule(KickoffTime.From(TestData.Kickoff.AddDays(7))).IsSuccess.ShouldBeTrue());
        var rescheduled = await LoadAsync(id);
        (rescheduled.Status, rescheduled.WasSuspended, rescheduled.Kickoff).ShouldBe((MatchStatus.Scheduled, true, KickoffTime.From(TestData.Kickoff.AddDays(7))));
    }

    [Fact]
    public async Task ListAsync_ReturnsSavedAndUnsavedMatchesOnce()
    {
        var (home, away) = await SaveTwoTeamsAsync();
        var savedId = await SaveMatchAsync(TestData.ScheduledMatch(home, away));
        await using var scope = database.CreateScope();
        var matches = scope.ServiceProvider.GetRequiredService<IMatchRepository>();
        var loaded = (await matches.FindAsync(savedId, Ct)).ShouldNotBeNull();
        var unsaved = TestData.ScheduledMatch(away, home, TestData.Kickoff.AddDays(7));
        await matches.AddAsync(unsaved, new ExternalId(TestData.NewSource(), "match-2"), Ct);

        var all = await matches.ListAsync(Ct);

        all.Count(m => ReferenceEquals(m, loaded)).ShouldBe(1);
        all.Count(m => ReferenceEquals(m, unsaved)).ShouldBe(1);
    }

    [Fact]
    public async Task AddExternalIdAsync_IsFoundBeforeAndAfterSave()
    {
        var (home, away) = await SaveTwoTeamsAsync();
        var id = await SaveMatchAsync(TestData.ScheduledMatch(home, away));
        var another = new ExternalId(TestData.NewSource(), "999");
        await using (var scope = database.CreateScope())
        {
            var matches = scope.ServiceProvider.GetRequiredService<IMatchRepository>();
            await matches.AddExternalIdAsync(id, another, Ct);

            (await matches.FindByExternalIdAsync(another, Ct)).ShouldNotBeNull().Id.ShouldBe(id);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<IMatchRepository>().FindByExternalIdAsync(another, Ct)).ShouldNotBeNull().Id.ShouldBe(id);
    }

    [Fact]
    public async Task ListAsync_InNewScope_ReturnsSavedMatchOnce()
    {
        // 本番は、ユースケースごとに新しいスコープ（追跡は空）。最初に一覧を読んでも、DB の行が入る
        var (home, away) = await SaveTwoTeamsAsync();
        var id = await SaveMatchAsync(TestData.ScheduledMatch(home, away));

        await using var scope = database.CreateScope();
        var all = await scope.ServiceProvider.GetRequiredService<IMatchRepository>().ListAsync(Ct);

        all.Count(m => m.Id == id).ShouldBe(1);
        all.Single(m => m.Id == id).Kickoff.ShouldBe(KickoffTime.From(TestData.Kickoff));
    }

    [Fact]
    public async Task SameValueFromDifferentSources_AreDifferentMatches()
    {
        // 取得元を差し替えたとき（AddExternalIdAsync）に、値の重なる ID から別の試合を返さない（保存の前と後の両方）
        var (home, away) = await SaveTwoTeamsAsync();
        var first = new ExternalId(TestData.NewSource(), "1");
        var second = new ExternalId(TestData.NewSource(), "1");
        MatchId firstId;
        MatchId secondId;
        await using (var scope = database.CreateScope())
        {
            var matches = scope.ServiceProvider.GetRequiredService<IMatchRepository>();
            var firstMatch = TestData.ScheduledMatch(home, away);
            var secondMatch = TestData.ScheduledMatch(away, home, TestData.Kickoff.AddDays(7));
            await matches.AddAsync(firstMatch, first, Ct);
            await matches.AddAsync(secondMatch, second, Ct);

            (await matches.FindByExternalIdAsync(first, Ct)).ShouldBeSameAs(firstMatch);
            (await matches.FindByExternalIdAsync(second, Ct)).ShouldBeSameAs(secondMatch);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
            (firstId, secondId) = (firstMatch.Id, secondMatch.Id);
        }

        await using var other = database.CreateScope();
        var reloaded = other.ServiceProvider.GetRequiredService<IMatchRepository>();
        (await reloaded.FindByExternalIdAsync(first, Ct)).ShouldNotBeNull().Id.ShouldBe(firstId);
        (await reloaded.FindByExternalIdAsync(second, Ct)).ShouldNotBeNull().Id.ShouldBe(secondId);
    }

    [Fact]
    public async Task ExternalIds_DifferingOnlyInCase_AreDifferentMatches()
    {
        // 取得元の ID は、大文字と小文字を区別して比べる（列の照合順序は BIN2）
        var (home, away) = await SaveTwoTeamsAsync();
        var source = TestData.NewSource();
        var upper = await SaveMatchAsync(TestData.ScheduledMatch(home, away), new ExternalId(source, "MATCH-A"));
        var lower = await SaveMatchAsync(TestData.ScheduledMatch(away, home, TestData.Kickoff.AddDays(7)), new ExternalId(source, "match-a"));

        await using var scope = database.CreateScope();
        var matches = scope.ServiceProvider.GetRequiredService<IMatchRepository>();
        upper.ShouldNotBe(lower);
        (await matches.FindByExternalIdAsync(new ExternalId(source, "MATCH-A"), Ct)).ShouldNotBeNull().Id.ShouldBe(upper);
        (await matches.FindByExternalIdAsync(new ExternalId(source, "match-a"), Ct)).ShouldNotBeNull().Id.ShouldBe(lower);
        (await matches.FindByExternalIdAsync(new ExternalId(source, "Match-A"), Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task AddAsync_MatchWithId_Throws()
    {
        var (home, away) = await SaveTwoTeamsAsync();
        var id = await SaveMatchAsync(TestData.ScheduledMatch(home, away));
        await using var scope = database.CreateScope();
        var matches = scope.ServiceProvider.GetRequiredService<IMatchRepository>();
        var saved = (await matches.FindAsync(id, Ct)).ShouldNotBeNull();

        (await Should.ThrowAsync<ArgumentException>(() => matches.AddAsync(saved, new ExternalId(TestData.NewSource(), "x"), Ct))).ParamName.ShouldBe("match");
    }

    private async Task<(TeamId Home, TeamId Away)> SaveTwoTeamsAsync()
    {
        var source = TestData.NewSource();
        return (await TestData.SaveTeamAsync(database, "ホーム", new ExternalId(source, "home")),
            await TestData.SaveTeamAsync(database, "アウェイ", new ExternalId(source, "away")));
    }

    private async Task<MatchId> SaveMatchAsync(Match match, ExternalId? externalId = null)
    {
        await using var scope = database.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMatchRepository>().AddAsync(match, externalId ?? new ExternalId(TestData.NewSource(), "match"), Ct);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return match.Id;
    }

    // 新しいスコープで読み出して変え、保存する
    private async Task ChangeAsync(MatchId id, Action<Match> change)
    {
        await using var scope = database.CreateScope();
        change((await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(id, Ct)).ShouldNotBeNull());
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    }

    // 新しいスコープで読み戻す
    private async Task<Match> LoadAsync(MatchId id)
    {
        await using var scope = database.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(id, Ct)).ShouldNotBeNull();
    }
}
