using Microsoft.Data.SqlClient;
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
    public async Task SameExternalIdNamingAConflictConstraint_StaysDbUpdateException()
    {
        // 409 にする一意の違反は、SQL Server の文の中の制約の名前で選ぶ（作業指示書の「4-1b の方針で決めたこと」）。重複したキーの値（取得元の ID）に、
        // 409 にする制約の名前が入っていても、取得元の ID の違反は 409 にしない（取り込みのキューのやり直しに任せる）。外部キーの名前（制約の違反の文と
        // 同じ二重引用符でも）も、一意の違反では見ない
        var shared = new ExternalId(TestData.NewSource(), "'IX_Tags_Kind_Name' 'PK_MyPredictions' \"FK_PlayerRatings_PlayerAppearances_MatchId_PlayerId\"");
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await first.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(Team.Create(TestData.NameOf("先のチーム")), shared, Ct);
        await second.ServiceProvider.GetRequiredService<ITeamRepository>().AddAsync(Team.Create(TestData.NameOf("あとのチーム")), shared, Ct);

        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        var exception = await Should.ThrowAsync<DbUpdateException>(() => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        exception.ShouldNotBeOfType<DbUpdateConcurrencyException>();
    }

    // SQL Server のエラーの文のひな形（sys.messages。言語は us_english と日本語）。EfUnitOfWork は、違反した制約の名前を、エラーの文から取り出す
    // （一意の違反は、一重引用符で囲んだ PK_ か IX_ で始まる最初の名前。制約の違反は、二重引用符で囲んだ FK_ で始まる最初の名前）。どちらの言語でも、
    // 制約の名前は、重複したキーの値と、DB と表の名前より前に出る（2601 の us_english では表の名前が前に出るが、dbo. で始まるので当たらない）。
    // テストの SQL Server のイメージを上げて文が変わったら、ここで落ちる（作業指示書の「4-1b-2 で決めたこと」）
    public static TheoryData<int, int, string> ConstraintErrorMessages => new()
    {
        { RawSql.ConstraintViolation, UsEnglish, "The %ls statement conflicted with the %ls constraint \"%.*ls\". The conflict occurred in database \"%.*ls\", table \"%.*ls\"%ls%.*ls%ls." },
        { RawSql.DuplicateKeyInUniqueIndex, UsEnglish, "Cannot insert duplicate key row in object '%.*ls' with unique index '%.*ls'. The duplicate key value is %ls." },
        { RawSql.DuplicateKeyInUniqueConstraint, UsEnglish, "Violation of %ls constraint '%.*ls'. Cannot insert duplicate key in object '%.*ls'. The duplicate key value is %ls." },
        { RawSql.ConstraintViolation, Japanese, "%1! ステートメントは %2! 制約 \"%3!\" と競合しています。競合が発生したのは、データベース \"%4!\"、テーブル \"%5!\"%6!%7!%8! です。" },
        { RawSql.DuplicateKeyInUniqueIndex, Japanese, "一意インデックス '%2!' を含むオブジェクト '%1!' には重複するキー行を挿入できません。重複するキーの値は %3! です。" },
        { RawSql.DuplicateKeyInUniqueConstraint, Japanese, "制約 '%2!' の %1! 違反。オブジェクト '%3!' には重複するキーを挿入できません。重複するキーの値は %4! です。" },
    };

    private const int UsEnglish = 1033;
    private const int Japanese = 1041;

    [Theory]
    [MemberData(nameof(ConstraintErrorMessages))]
    public async Task ConstraintErrorMessage_HasTheShapeThatEfUnitOfWorkReads(int number, int languageId, string expected) =>
        (await RawSql.ScalarAsync(
            database,
            "SELECT text FROM sys.messages WHERE message_id = @number AND language_id = @language",
            new SqlParameter("@number", number),
            new SqlParameter("@language", languageId))).ShouldBe(expected);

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
