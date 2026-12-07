using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// モデルのバージョン（ModelVersions。作業指示書の「4-1c で決めたこと」の③と⑤）。アプリは書かず、4-7 で手で INSERT するので、
/// Domain が受け付ける範囲と UTC と名前の CHECK、変えず消さないトリガーを、SQL で直接入れて確かめる。入れた行は、リポジトリから
/// Domain の作り方を通して、同じ値で読み戻す。行を消せないので、同じクラスのテストが入れたバージョンも残る（名前で探す）。
/// </summary>
public class ModelVersionTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    // トリガーの THROW の番号（ユーザー定義のエラー）
    private const int RejectedByTrigger = 50000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Elo の設定の境目（それぞれ、ほかの2つは範囲の中）。DB が受け付けるのは、Domain の EloSettings.Create が受け付けるときだけ。</summary>
    public static TheoryData<double, double, double> EloBoundaries => new()
    {
        { 0, 50, 0.8 },
        { 1e-300, 50, 0.8 },
        { 100, 50, 0.8 },
        { Math.BitIncrement(100.0), 50, 0.8 },
        { 20, -1e-300, 0.8 },
        { 20, 0, 0.8 },
        { 20, 400, 0.8 },
        { 20, Math.BitIncrement(400.0), 0.8 },
        { 20, 50, -1e-300 },
        { 20, 50, 0 },
        { 20, 50, 1 },
        { 20, 50, Math.BitIncrement(1.0) },
    };

    [Fact]
    public async Task InsertedRow_IsReadBackThroughTheDomainWithTheSameValues()
    {
        var name = ModelData.NewVersionName();
        var cutoff = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(1234567);
        await ModelData.InsertVersionAsync(database, name.Value, eloK: 24.5, eloHomeAdvantage: 61.25, eloCarryOver: 0.75, cutoff, beatsBaselines: false);

        var version = await ReadAsync(name);

        version.ShouldBe(ModelVersion.Create(
            name,
            EloSettings.Create(24.5, 61.25, 0.75).Value,
            GoalModelCoefficients.Create(ModelData.HomeIntercept, ModelData.AwayIntercept, ModelData.Slope).Value,
            KickoffTime.From(cutoff),
            beatsBaselines: false));
        version.Coefficients.HomeIntercept.ShouldBeBitIdentical(ModelData.HomeIntercept, "HomeIntercept");
        version.Coefficients.AwayIntercept.ShouldBeBitIdentical(ModelData.AwayIntercept, "AwayIntercept");
        version.Coefficients.Slope.ShouldBeBitIdentical(ModelData.Slope, "Slope");
        version.CoefficientsDataCutoff.Utc.ShouldBeExactly(cutoff, "CoefficientsDataCutoff");
    }

    [Fact]
    public async Task BeatsBaselines_TrueIsReadBackAsTrue()
    {
        var name = ModelData.NewVersionName();
        await ModelData.InsertVersionAsync(database, name.Value, beatsBaselines: true);

        (await ReadAsync(name)).BeatsBaselines.ShouldBeTrue();
    }

    [Fact]
    public async Task ListAsync_OrdersByTheNameInOrdinalOrder()
    {
        // 大文字は小文字より前（序数の順）。入れた順とも違う順にする
        var prefix = "order-" + Guid.NewGuid().ToString("N")[..8] + "-";
        foreach (var suffix in new[] { "b", "B", "a" })
        {
            await ModelData.InsertVersionAsync(database, prefix + suffix);
        }

        await using var scope = database.CreateScope();
        var versions = await scope.ServiceProvider.GetRequiredService<IModelVersionRepository>().ListAsync(Ct);

        versions.Select(v => v.Name.Value).Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .ShouldBe([prefix + "B", prefix + "a", prefix + "b"]);
    }

    [Theory]
    [MemberData(nameof(EloBoundaries))]
    public async Task EloSettings_AreAcceptedExactlyWhenTheDomainAcceptsThem(double k, double homeAdvantage, double carryOver)
    {
        var name = ModelData.NewVersionName().Value;
        var insert = () => ModelData.InsertVersionAsync(database, name, k, homeAdvantage, carryOver);

        if (EloSettings.Create(k, homeAdvantage, carryOver).IsSuccess)
        {
            await insert();
        }
        else
        {
            (await RawSql.RejectedAsync(insert)).ShouldBe(RawSql.ConstraintViolation);
        }
    }

    // 名前は、このクラスのほかのテストが入れない名前にする（末尾の空白だけが違う名前は、= で比べると同じ名前になるので、ほかのテストが
    // 先に入れていると、CHECK より先に主キーの違反になる。xUnit v3 は、テストの順番を決めていない。手元とリポジトリの写しで順番が違った）
    [Theory]
    [InlineData(" rejected")]
    [InlineData("rejected name")]
    [InlineData("rejected ")]
    [InlineData("rejected\u00A0name")]
    [InlineData("rejected\t")]
    [InlineData("é")]
    [InlineData("Ａ")]
    [InlineData("rejected/2")]
    [InlineData("")]
    public async Task Name_OutsideAsciiLettersDigitsAndHyphenDotUnderscore_IsRejected(string name)
    {
        (await RawSql.RejectedAsync(() => ModelData.InsertVersionAsync(database, name))).ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public async Task Name_LongerThanFiftyCharacters_IsRejected()
    {
        (await RawSql.RejectedAsync(() => ModelData.InsertVersionAsync(database, new string('x', 51)))).ShouldBe(RawSql.StringTruncated);
    }

    [Theory]
    [InlineData("2026-08-01-v1.a_B")]
    [InlineData("v1")]
    [InlineData("V1")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public async Task Name_OfAsciiLettersDigitsAndHyphenDotUnderscore_IsAcceptedAndReadBack(string name)
    {
        // 大文字と小文字は別の名前（BIN2）。50文字ちょうどまで
        await ModelData.InsertVersionAsync(database, name);

        (await ReadAsync(TestData.NameOf(name))).Name.Value.ShouldBe(name);
    }

    [Fact]
    public async Task Name_AlreadyRegistered_IsRejected()
    {
        var name = ModelData.NewVersionName().Value;
        await ModelData.InsertVersionAsync(database, name);

        (await RawSql.RejectedAsync(() => ModelData.InsertVersionAsync(database, name, eloK: 30))).ShouldBe(RawSql.DuplicateKeyInUniqueConstraint);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(-3)]
    public async Task Cutoff_WithAnOffsetOtherThanUtc_IsRejected(int offsetHours)
    {
        var cutoff = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.FromHours(offsetHours));

        (await RawSql.RejectedAsync(() => ModelData.InsertVersionAsync(database, ModelData.NewVersionName().Value, coefficientsDataCutoff: cutoff)))
            .ShouldBe(RawSql.ConstraintViolation);
    }

    [Theory]
    [InlineData("SWITCHOFFSET(CAST(@cutoff AS datetimeoffset(7)), '+00:00')", "2026-07-01T09:00:00.1234567+09:00")]
    [InlineData("CAST(@cutoff AS datetimeoffset(7))", "2026-07-01T00:00:00.1234567")]
    public async Task Cutoff_ConvertedToUtcOrWrittenWithoutAnOffset_IsAcceptedAsTheSameInstant(string expression, string text)
    {
        // 4-7 で手で入れるときの書き方: 日本時間で書くなら SWITCHOFFSET で UTC に直す。時差を書かない文字列は UTC として入る
        var name = ModelData.NewVersionName();
        await RawSql.ExecuteAsync(
            database,
            "INSERT INTO ModelVersions (Name, EloK, EloHomeAdvantage, EloCarryOver, HomeIntercept, AwayIntercept, Slope, CoefficientsDataCutoff, BeatsBaselines) "
            + $"VALUES (@name, 20, 50, 0.8, 0.3, 0.07, 0.14, {expression}, 1)",
            new SqlParameter("@name", name.Value),
            new SqlParameter("@cutoff", text));

        (await ReadAsync(name)).CoefficientsDataCutoff.Utc
            .ShouldBeExactly(new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(1234567), "CoefficientsDataCutoff");
    }

    [Fact]
    public async Task Update_IsRejectedByTheTriggerAndTheRowIsUnchanged()
    {
        var name = ModelData.NewVersionName();
        await ModelData.InsertVersionAsync(database, name.Value);

        (await RawSql.RejectedAsync(() => RawSql.ExecuteAsync(
            database, "UPDATE ModelVersions SET EloK = 30 WHERE Name = @name", new SqlParameter("@name", name.Value)))).ShouldBe(RejectedByTrigger);

        (await ReadAsync(name)).Elo.K.ShouldBe(20.0);
    }

    [Fact]
    public async Task Delete_OfAnUnreferencedRow_IsRejectedByTheTriggerAndTheRowRemains()
    {
        var name = ModelData.NewVersionName();
        await ModelData.InsertVersionAsync(database, name.Value);

        (await RawSql.RejectedAsync(() => RawSql.ExecuteAsync(
            database, "DELETE FROM ModelVersions WHERE Name = @name", new SqlParameter("@name", name.Value)))).ShouldBe(RejectedByTrigger);

        (await ReadAsync(name)).Name.ShouldBe(name);
    }

    [Fact]
    public async Task Delete_OfAReferencedRow_IsRejectedByTheForeignKey()
    {
        // 外部キーは、トリガー（AFTER）より先に確かめられる
        var name = await ModelData.InsertNewVersionAsync(database);
        var (_, _, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        await using (var scope = database.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IForecastRepository>()
                .AddAsync(ModelData.NewForecast(matches[0], name, TestData.BeforeKickoff), Ct);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        (await RawSql.RejectedAsync(() => RawSql.ExecuteAsync(
            database, "DELETE FROM ModelVersions WHERE Name = @name", new SqlParameter("@name", name.Value)))).ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public async Task UpdateAndDelete_ThatChangeNoRows_AreAccepted()
    {
        // トリガーが断るのは、変える行があるときだけ
        await RawSql.ExecuteAsync(database, "UPDATE ModelVersions SET EloK = 30 WHERE Name = N'no-such-version'");
        await RawSql.ExecuteAsync(database, "DELETE FROM ModelVersions WHERE Name = N'no-such-version'");
    }

    private async Task<ModelVersion> ReadAsync(Name name)
    {
        await using var scope = database.CreateScope();
        var versions = await scope.ServiceProvider.GetRequiredService<IModelVersionRepository>().ListAsync(Ct);
        return versions.Single(v => v.Name == name);
    }
}
