using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// DB の制約（マイグレーションで作るもの）。Domain を通すと作れない行（同じチームどうしの試合など）は、手で流す SQL でも入らないように、
/// テストから SQL で直接入れて、DB が断ることを確かめる（生の SQL を禁じる依存ルールのテストは、Infrastructure だけが対象で、
/// テストのプロジェクトは対象外）。
/// </summary>
public class ConstraintTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    // SQL Server のエラー番号: 制約の違反（CHECK、外部キー）と、長すぎる値
    private const int ConstraintViolation = 547;
    private const int StringTruncated = 2628;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Match_ValidRow_IsAccepted()
    {
        // ほかのテストが、正しい行との違いだけで断られていることの確認
        var (home, away) = await SaveTwoTeamsAsync();

        await InsertMatchAsync(1_000_000_001, home, away, "Finished", 2, 1);
    }

    [Fact]
    public async Task Match_SameTeams_IsRejected()
    {
        var (home, _) = await SaveTwoTeamsAsync();

        (await RejectedAsync(() => InsertMatchAsync(1_000_000_002, home, home, "Scheduled", null, null))).ShouldBe(ConstraintViolation);
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(null, 0)]
    public async Task Match_OnlyOneSideOfScore_IsRejected(int? homeGoals, int? awayGoals)
    {
        var (home, away) = await SaveTwoTeamsAsync();

        (await RejectedAsync(() => InsertMatchAsync(1_000_000_003, home, away, "Finished", homeGoals, awayGoals))).ShouldBe(ConstraintViolation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2")]
    [InlineData("finished")]
    [InlineData("Unknown")]
    public async Task Match_StatusNotDefinedName_IsRejected(string status)
    {
        // EF Core の標準の変換は、空の文字列や数字の文字列も列挙の値として読んでしまうので、DB に入らないようにする
        var (home, away) = await SaveTwoTeamsAsync();

        (await RejectedAsync(() => InsertMatchAsync(1_000_000_004, home, away, status, null, null))).ShouldBe(ConstraintViolation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Match_MissingTeam_IsRejected(bool homeIsMissing)
    {
        var (home, away) = await SaveTwoTeamsAsync();
        var missing = new TeamId(int.MaxValue);

        (await RejectedAsync(() => InsertMatchAsync(1_000_000_005, homeIsMissing ? missing : home, homeIsMissing ? away : missing, "Scheduled", null, null)))
            .ShouldBe(ConstraintViolation);
    }

    [Fact]
    public async Task TeamExternalId_MissingTeam_IsRejected()
    {
        (await RejectedAsync(() => ExecuteAsync(
            "INSERT INTO TeamExternalIds (Source, Value, TeamId) VALUES (@source, N'team-1', @teamId)",
            new SqlParameter("@source", TestData.NewSource()),
            new SqlParameter("@teamId", int.MaxValue)))).ShouldBe(ConstraintViolation);
    }

    [Fact]
    public async Task MatchExternalId_MissingMatch_IsRejected()
    {
        (await RejectedAsync(() => ExecuteAsync(
            "INSERT INTO MatchExternalIds (Source, Value, MatchId) VALUES (@source, N'match-1', @matchId)",
            new SqlParameter("@source", TestData.NewSource()),
            new SqlParameter("@matchId", int.MaxValue)))).ShouldBe(ConstraintViolation);
    }

    [Fact]
    public async Task ExternalId_TooLong_FailsWithoutTruncating()
    {
        // 取得元の ID の値は100文字まで。長すぎる値は、黙って切らずにエラーにする（4-3 で、形式の誤りとして先に外す）
        await using var scope = database.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITeamRepository>()
            .AddAsync(Team.Create(TestData.NameOf("チーム1")), new ExternalId(TestData.NewSource(), new string('9', 101)), Ct);

        var exception = await Should.ThrowAsync<DbUpdateException>(() => scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        exception.InnerException.ShouldBeOfType<SqlException>().Number.ShouldBe(StringTruncated);
    }

    private async Task<(TeamId Home, TeamId Away)> SaveTwoTeamsAsync()
    {
        var source = TestData.NewSource();
        return (await TestData.SaveTeamAsync(database, "ホーム", new ExternalId(source, "home")),
            await TestData.SaveTeamAsync(database, "アウェイ", new ExternalId(source, "away")));
    }

    // ID は、シーケンスの採番とぶつからない大きな値を、テストごとに変えて使う（断られた行は残らない）
    private Task InsertMatchAsync(int id, TeamId home, TeamId away, string status, int? homeGoals, int? awayGoals) =>
        ExecuteAsync(
            "INSERT INTO Matches (Id, Season, Kickoff, HomeTeamId, AwayTeamId, Status, WasSuspended, HomeGoals, AwayGoals) " +
            "VALUES (@id, N'2026-27', @kickoff, @home, @away, @status, 0, @homeGoals, @awayGoals)",
            new SqlParameter("@id", id),
            new SqlParameter("@kickoff", TestData.Kickoff),
            new SqlParameter("@home", home.Value),
            new SqlParameter("@away", away.Value),
            new SqlParameter("@status", status),
            new SqlParameter("@homeGoals", (object?)homeGoals ?? DBNull.Value),
            new SqlParameter("@awayGoals", (object?)awayGoals ?? DBNull.Value));

    private async Task ExecuteAsync(string sql, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<int> RejectedAsync(Func<Task> insert) => (await Should.ThrowAsync<SqlException>(insert)).Number;
}
