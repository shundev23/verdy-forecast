using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// モデルの予想とレーティングと答え合わせの表の、DB の制約（作業指示書の「4-1c で決めたこと」）。Domain を通すと作れない行
/// （予想スコアの一致の片方だけ、使った予想の一部だけ、定義されていない対象、ない試合やバージョンへの参照）を、SQL で直接入れて、
/// DB が断ることを確かめる。ほかのテストが、正しい行との違いだけで断られていることは、正しい行が入るテストで確かめる。
/// </summary>
public class ModelConstraintTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private const int ConstraintViolation = RawSql.ConstraintViolation;

    // 使った予想の列（そろうか、全部空か）
    private static readonly string[] _forecastColumns = ["ModelVersionName", "ForecastCreatedAt", "ForecastDataAsOf"];

    [Fact]
    public async Task Evaluation_ValidRows_AreAccepted()
    {
        var (match, version) = await SaveMatchAndVersionAsync();

        await InsertEvaluationAsync(match, "Model", version, score: true, forecast: _forecastColumns);
        await InsertEvaluationAsync(match, "UniformBaseline", version, score: false, forecast: []);
    }

    [Theory]
    [InlineData("ExactScore")]
    [InlineData("GoalDifference")]
    public async Task Evaluation_OnlyOneOfTheScoreColumns_IsRejected(string column)
    {
        var (match, version) = await SaveMatchAndVersionAsync();
        var values = EvaluationValues(match, "Model", version, score: false, forecast: _forecastColumns);
        values[column] = true;

        (await RawSql.RejectedAsync(() => RawSql.InsertAsync(database, "Evaluations", values))).ShouldBe(ConstraintViolation);
    }

    [Theory]
    [InlineData("ModelVersionName")]
    [InlineData("ForecastCreatedAt")]
    [InlineData("ForecastDataAsOf")]
    public async Task Evaluation_UsedForecastWithOneColumnMissing_IsRejected(string missing)
    {
        var (match, version) = await SaveMatchAndVersionAsync();

        (await RawSql.RejectedAsync(() => InsertEvaluationAsync(match, "Model", version, score: true, forecast: [.. _forecastColumns.Where(c => c != missing)])))
            .ShouldBe(ConstraintViolation);
    }

    [Theory]
    [InlineData("ModelVersionName")]
    [InlineData("ForecastCreatedAt")]
    [InlineData("ForecastDataAsOf")]
    public async Task Evaluation_UsedForecastWithOnlyOneColumn_IsRejected(string present)
    {
        var (match, version) = await SaveMatchAndVersionAsync();

        (await RawSql.RejectedAsync(() => InsertEvaluationAsync(match, "Model", version, score: true, forecast: [present]))).ShouldBe(ConstraintViolation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("model")]
    [InlineData("Uniform")]
    public async Task Evaluation_SubjectNotADefinedName_IsRejected(string subject)
    {
        // EF Core の標準の変換は、空の文字列や数字の文字列も列挙の値として読んでしまうので、DB に入らないようにする
        var (match, version) = await SaveMatchAndVersionAsync();

        (await RawSql.RejectedAsync(() => InsertEvaluationAsync(match, subject, version, score: false, forecast: []))).ShouldBe(ConstraintViolation);
    }

    [Fact]
    public async Task Evaluation_UnknownMatchOrVersion_IsRejected()
    {
        var (match, version) = await SaveMatchAndVersionAsync();

        (await RawSql.RejectedAsync(() => InsertEvaluationAsync(new MatchId(int.MaxValue), "UniformBaseline", version, score: false, forecast: [])))
            .ShouldBe(ConstraintViolation);
        (await RawSql.RejectedAsync(() => InsertEvaluationAsync(match, "Model", TestData.NameOf("no-such-version"), score: true, forecast: _forecastColumns)))
            .ShouldBe(ConstraintViolation);
    }

    [Fact]
    public async Task Forecast_ValidRowAndUnknownMatchOrVersion()
    {
        var (match, version) = await SaveMatchAndVersionAsync();

        // ID は、HiLo で取る番号（小さい数）と重ならない、行ごとに違う値にする（主キーの違反と取り違えないように）
        await RawSql.InsertAsync(database, "Forecasts", ForecastValues(1_000_000_001, match, version));
        (await RawSql.RejectedAsync(() => RawSql.InsertAsync(database, "Forecasts", ForecastValues(1_000_000_002, new MatchId(int.MaxValue), version))))
            .ShouldBe(ConstraintViolation);
        (await RawSql.RejectedAsync(() => RawSql.InsertAsync(database, "Forecasts", ForecastValues(1_000_000_003, match, TestData.NameOf("no-such-version")))))
            .ShouldBe(ConstraintViolation);
    }

    [Theory]
    [InlineData("ModelVersionName")]
    [InlineData("MatchId")]
    [InlineData("HomeTeamId")]
    [InlineData("AwayTeamId")]
    public async Task TeamRating_UnknownVersionMatchOrTeam_IsRejected(string column)
    {
        var (match, version) = await SaveMatchAndVersionAsync();
        var (home, away) = await TeamsOfAsync(match);
        var valid = TeamRatingValues(version, match, home, away);
        await RawSql.InsertAsync(database, "TeamRatings", valid);
        var (otherMatch, _) = await SaveMatchAndVersionAsync();
        var invalid = TeamRatingValues(version, otherMatch, home, away);
        invalid[column] = column == "ModelVersionName" ? "no-such-version" : (object)int.MaxValue;

        (await RawSql.RejectedAsync(() => RawSql.InsertAsync(database, "TeamRatings", invalid))).ShouldBe(ConstraintViolation);
    }

    [Fact]
    public void NewTables_HaveNoUniqueIndexAndOnlyIdsInTheirPrimaryKeys()
    {
        // 一意の違反の SQL Server の文には、重複したキーの値が入る。予想の中身（確率、期待得点、Elo）がそこに出ないように、
        // 予想とレーティングと答え合わせの表の一意の決まりは、ID と名前だけの主キーにする（脅威モデルの T26、T11）。DB にはつながない
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);
        var tables = db.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables
            .Where(table => table.Name is "ModelVersions" or "Forecasts" or "TeamRatings" or "Evaluations" or "ProcessedMessages")
            .ToList();

        tables.Count.ShouldBe(5);
        tables.SelectMany(table => table.Indexes).Where(index => index.IsUnique).ShouldBeEmpty();
        tables.SelectMany(table => table.UniqueConstraints.Where(constraint => constraint.Name != table.PrimaryKey?.Name)).ShouldBeEmpty();
        tables.Select(table => (table.Name, string.Join(",", table.PrimaryKey!.Columns.Select(column => column.Name)))).ShouldBe(
            [
                ("ModelVersions", "Name"),
                ("Forecasts", "Id"),
                ("TeamRatings", "ModelVersionName,MatchId"),
                ("Evaluations", "MatchId,Subject"),
                ("ProcessedMessages", "MessageId"),
            ],
            ignoreOrder: true);
    }

    private static Dictionary<string, object?> EvaluationValues(MatchId match, string subject, Name version, bool score, IReadOnlyCollection<string> forecast) =>
        new()
        {
            ["MatchId"] = match.Value,
            ["Subject"] = subject,
            ["Rps"] = 0.25,
            ["Brier"] = 0.5,
            ["LogLoss"] = 0.75,
            ["Hit"] = true,
            ["ExactScore"] = score ? false : null,
            ["GoalDifference"] = score ? true : null,
            ["ModelVersionName"] = forecast.Contains("ModelVersionName") ? version.Value : null,
            ["ForecastCreatedAt"] = forecast.Contains("ForecastCreatedAt") ? TestData.BeforeKickoff : null,
            ["ForecastDataAsOf"] = forecast.Contains("ForecastDataAsOf") ? TestData.BeforeKickoff.AddHours(-1) : null,
        };

    private static Dictionary<string, object?> ForecastValues(int id, MatchId match, Name version) =>
        new()
        {
            ["Id"] = id,
            ["MatchId"] = match.Value,
            ["ModelVersionName"] = version.Value,
            ["CreatedAt"] = TestData.BeforeKickoff,
            ["DataAsOf"] = TestData.BeforeKickoff.AddHours(-1),
            ["HomeRatingBefore"] = 1510.0,
            ["AwayRatingBefore"] = 1490.0,
            ["HomeExpectedGoals"] = 1.5,
            ["AwayExpectedGoals"] = 1.0,
            ["HomeWinProbability"] = 0.5,
            ["DrawProbability"] = 0.25,
            ["AwayWinProbability"] = 0.25,
            ["ScoreDistribution"] = "[]",
            ["EloStartSeason"] = "2025",
        };

    private static Dictionary<string, object?> TeamRatingValues(Name version, MatchId match, TeamId home, TeamId away) =>
        new()
        {
            ["ModelVersionName"] = version.Value,
            ["MatchId"] = match.Value,
            ["Kickoff"] = TestData.Kickoff,
            ["HomeTeamId"] = home.Value,
            ["HomeBefore"] = 1500.0,
            ["HomeAfter"] = 1510.0,
            ["AwayTeamId"] = away.Value,
            ["AwayBefore"] = 1500.0,
            ["AwayAfter"] = 1490.0,
        };

    private Task InsertEvaluationAsync(MatchId match, string subject, Name version, bool score, IReadOnlyCollection<string> forecast) =>
        RawSql.InsertAsync(database, "Evaluations", EvaluationValues(match, subject, version, score, forecast));

    private async Task<(MatchId Match, Name Version)> SaveMatchAndVersionAsync()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (matchId, _) = await TestData.SaveScheduledMatchAsync(database);
        return (matchId, version);
    }

    private async Task<(TeamId Home, TeamId Away)> TeamsOfAsync(MatchId matchId)
    {
        await using var scope = database.CreateScope();
        var match = (await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(matchId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
        return (match.HomeTeamId, match.AwayTeamId);
    }
}
