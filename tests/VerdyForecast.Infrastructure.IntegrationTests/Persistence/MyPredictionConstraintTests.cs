using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// MyPredictions の DB の制約（マイグレーションで作るもの）。EF Core 10 は、任意の複合型（％、写し）が null かを1つの列だけで決め、
/// ほかの列の NULL を 0 などで埋めて読むので、片方だけの行を DB に入れない。写しは、見せた日時があるときだけ、必ずある（作業指示書 4-1）。
/// 行はテストから SQL で直接入れる（ConstraintTests と同じ）。
/// </summary>
public class MyPredictionConstraintTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    // 写しの列のうち、写しがあれば必ず値があるもの
    private static readonly string[] _requiredSnapshotColumns =
    [
        "SnapshotChoice", "SnapshotPredictedGoalsFor", "SnapshotPredictedGoalsAgainst",
        "SnapshotEvaluationWin", "SnapshotEvaluationDraw", "SnapshotEvaluationLoss", "SnapshotEvaluationSource", "SnapshotUpdatedAt",
    ];

    private static readonly string[] _percentColumns = ["PercentWin", "PercentDraw", "PercentLoss"];

    private static readonly string[] _snapshotPercentColumns = ["SnapshotPercentWin", "SnapshotPercentDraw", "SnapshotPercentLoss"];

    [Fact]
    public async Task RevealedRowWithPercentages_IsAccepted() =>
        await InsertAsync(await NewMatchAsync(), []);

    [Fact]
    public async Task RevealedRowWithoutPercentages_IsAccepted() =>
        await InsertAsync(await NewMatchAsync(), ["PercentWin", "PercentDraw", "PercentLoss", .. _snapshotPercentColumns]);

    [Fact]
    public async Task NotRevealedRow_IsAccepted() =>
        await InsertAsync(await NewMatchAsync(), ["ModelRevealedAt", .. _requiredSnapshotColumns, .. _snapshotPercentColumns]);

    // CHECK の条件を、列ごとに確かめる（どの列の条件を外しても、どれかの行が通ってしまうようにする。ただし、写しの CHECK の「見せていない」側の
    // 写しの％は、1列だけ外しても、写しの％の CHECK が同じ行を断るので、結果は変わらない）
    public static TheoryData<string, string[]> PartlyNullRows
    {
        get
        {
            var rows = new TheoryData<string, string[]>
            {
                { "写しはあるのに、見せた日時がない", ["ModelRevealedAt"] },
                { "見せた日時はあるのに、写しがない", [.. _requiredSnapshotColumns, .. _snapshotPercentColumns] },
                { "見せていないのに、写しの％だけある", ["ModelRevealedAt", .. _requiredSnapshotColumns] },
            };

            // 3つそろうか全部空の組（％と写しの％）で、1つだけ欠ける行と、1つだけある行
            foreach (var group in new[] { _percentColumns, _snapshotPercentColumns })
            {
                foreach (var column in group)
                {
                    rows.Add($"{column} だけが欠ける", [column]);
                    rows.Add($"{column} だけがある", [.. group.Where(other => other != column)]);
                }
            }

            // 写しで必ず値がある列の、見せた日時はあるのに1つだけ欠ける行と、見せていないのに1つだけある行
            // （写しの％の列は、1列だけ外しても写しの％の CHECK が断るので、3列まとめて、上の「写しの％だけある」で確かめる）
            foreach (var column in _requiredSnapshotColumns)
            {
                rows.Add($"見せた日時はあるのに、{column} が欠ける", [column]);
                rows.Add(
                    $"見せていないのに、{column} だけがある",
                    ["ModelRevealedAt", .. _requiredSnapshotColumns.Where(other => other != column), .. _snapshotPercentColumns]);
            }

            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(PartlyNullRows))]
    public async Task PartlyNullRow_IsRejected(string description, string[] nullColumns)
    {
        var matchId = await NewMatchAsync();

        (await RawSql.RejectedAsync(() => InsertAsync(matchId, nullColumns))).ShouldBe(RawSql.ConstraintViolation, description);
    }

    [Theory]
    [InlineData("Choice", "")]
    [InlineData("Choice", "win")]
    [InlineData("Choice", "0")]
    [InlineData("EvaluationSource", "entered")]
    [InlineData("EvaluationSource", "ConvertedByRuleV2")]
    [InlineData("SnapshotChoice", "Lose")]
    [InlineData("SnapshotChoice", "win")]
    [InlineData("SnapshotEvaluationSource", "")]
    [InlineData("SnapshotEvaluationSource", "entered")]
    public async Task EnumNotDefinedName_IsRejected(string column, string value)
    {
        var matchId = await NewMatchAsync();

        (await RawSql.RejectedAsync(() => InsertAsync(matchId, [], (column, value)))).ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public async Task MissingMatch_IsRejected() =>
        (await RawSql.RejectedAsync(() => InsertAsync(new MatchId(int.MaxValue), []))).ShouldBe(RawSql.ConstraintViolation);

    private async Task<MatchId> NewMatchAsync() => (await TestData.SaveScheduledMatchAsync(database)).MatchId;

    // 見せたあとの正しい行（％あり）から、指定の列を NULL にし、指定の値に変えて入れる
    private Task InsertAsync(MatchId matchId, string[] nullColumns, params (string Column, object Value)[] changes)
    {
        var enteredAt = TestData.BeforeKickoff;
        var row = new Dictionary<string, object?>
        {
            ["MatchId"] = matchId.Value,
            ["Choice"] = "Win",
            ["PredictedGoalsFor"] = 2,
            ["PredictedGoalsAgainst"] = 1,
            ["PercentWin"] = 50,
            ["PercentDraw"] = 30,
            ["PercentLoss"] = 20,
            ["EvaluationWin"] = 50,
            ["EvaluationDraw"] = 30,
            ["EvaluationLoss"] = 20,
            ["EvaluationSource"] = "Entered",
            ["EnteredAt"] = enteredAt,
            ["UpdatedAt"] = enteredAt,
            ["ModelRevealedAt"] = enteredAt.AddMinutes(1),
            ["SnapshotChoice"] = "Win",
            ["SnapshotPredictedGoalsFor"] = 2,
            ["SnapshotPredictedGoalsAgainst"] = 1,
            ["SnapshotPercentWin"] = 50,
            ["SnapshotPercentDraw"] = 30,
            ["SnapshotPercentLoss"] = 20,
            ["SnapshotEvaluationWin"] = 50,
            ["SnapshotEvaluationDraw"] = 30,
            ["SnapshotEvaluationLoss"] = 20,
            ["SnapshotEvaluationSource"] = "Entered",
            ["SnapshotUpdatedAt"] = enteredAt,
        };
        foreach (var column in nullColumns)
        {
            row[column] = null;
        }

        foreach (var (column, value) in changes)
        {
            row[column] = value;
        }

        return RawSql.InsertAsync(database, "MyPredictions", row);
    }
}
