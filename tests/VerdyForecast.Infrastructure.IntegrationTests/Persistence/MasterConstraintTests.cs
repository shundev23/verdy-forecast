using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// Players と Tags の DB の制約（マイグレーションで作るもの）。列挙の列は、定義された名前だけを入れる（EF Core の標準の変換は、
/// 空の文字列や数字の文字列も列挙の値として読んでしまうため）。行はテストから SQL で直接入れる（ConstraintTests と同じ）。
/// </summary>
public class MasterConstraintTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    // ID は、シーケンスの採番とぶつからない大きな値を、テストごとに変えて使う（断られた行は残らない）
    private static int _lastId = 1_000_000_000;

    [Fact]
    public async Task Player_ValidRow_IsAccepted() =>
        await InsertPlayerAsync("Goalkeeper");

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("forward")]
    [InlineData("FW")]
    public async Task Player_PositionNotDefinedName_IsRejected(string position) =>
        (await RawSql.RejectedAsync(() => InsertPlayerAsync(position))).ShouldBe(RawSql.ConstraintViolation);

    [Fact]
    public async Task Tag_ValidRow_IsAccepted() =>
        await InsertTagAsync("Bad");

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("good")]
    [InlineData("Neutral")]
    public async Task Tag_KindNotDefinedName_IsRejected(string kind) =>
        (await RawSql.RejectedAsync(() => InsertTagAsync(kind))).ShouldBe(RawSql.ConstraintViolation);

    // 在籍中でない選手で入れる（在籍中の背番号の一意の索引に、ほかのテストの選手とぶつからないように）
    private Task InsertPlayerAsync(string position) =>
        RawSql.InsertAsync(database, "Players", new Dictionary<string, object?>
        {
            ["Id"] = Interlocked.Increment(ref _lastId),
            ["Name"] = "選手",
            ["ShirtNumber"] = 10,
            ["Position"] = position,
            ["IsActive"] = false,
        });

    private Task InsertTagAsync(string kind) =>
        RawSql.InsertAsync(database, "Tags", new Dictionary<string, object?>
        {
            ["Id"] = Interlocked.Increment(ref _lastId),
            ["Name"] = TestData.NewTagName().Value,
            ["Kind"] = kind,
            ["Keywords"] = string.Empty,
            ["IsActive"] = true,
        });
}
