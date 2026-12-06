using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 試合後のレビューの表の DB の制約（マイグレーションで作るもの。作業指示書の「4-1b の方針で決めたこと」の②と「レビューの子の表」）。
/// 子の表の行は、レビューと、選手・タグ・出場の記録への外部キーで、ない相手を指せない。MVP は1試合に1人。外部キーは、DB ではどれもカスケードしない
/// （消そうとすると断られる）。行はテストから SQL で直接入れる（ConstraintTests と同じ）。
/// </summary>
public class MatchReviewConstraintTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task ValidRows_AreAccepted()
    {
        var (matchId, playerId, tagId) = await NewMatchPlayerAndTagAsync();

        await InsertReviewAsync(matchId, new string('あ', 2000));
        await InsertAppearanceAsync(matchId, playerId);
        await InsertRatingAsync(matchId, playerId);
        await InsertMvpAsync(matchId, playerId);
        await InsertReviewTagAsync(matchId, tagId, "Suggested");
        await InsertStatsAsync(matchId);
    }

    [Fact]
    public async Task Review_MissingMatch_IsRejected() =>
        (await RawSql.RejectedAsync(() => InsertReviewAsync(int.MaxValue))).ShouldBe(RawSql.ConstraintViolation);

    [Fact]
    public async Task Review_MemoLongerThan2000_IsRejected()
    {
        var (matchId, _, _) = await NewMatchPlayerAndTagAsync();

        (await RawSql.RejectedAsync(() => InsertReviewAsync(matchId, new string('あ', 2001)))).ShouldBe(RawSql.StringTruncated);
    }

    [Theory]
    [InlineData("PlayerAppearances")]
    [InlineData("ReviewTags")]
    [InlineData("MatchStats")]
    public async Task ChildRow_WithoutReview_IsRejected(string table)
    {
        // 採点と MVP は、出場の記録への外部キーもあるので、ここでは確かめられない（出場の記録が、レビューなしでは入らない）
        var (matchId, playerId, tagId) = await NewMatchPlayerAndTagAsync();
        Func<Task> insert = table switch
        {
            "PlayerAppearances" => () => InsertAppearanceAsync(matchId, playerId),
            "ReviewTags" => () => InsertReviewTagAsync(matchId, tagId, "Manual"),
            _ => () => InsertStatsAsync(matchId),
        };

        (await RawSql.RejectedAsync(insert)).ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public async Task Appearance_MissingPlayer_IsRejected()
    {
        var (matchId, _, _) = await NewReviewAsync();

        (await RawSql.RejectedAsync(() => InsertAppearanceAsync(matchId, int.MaxValue))).ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public async Task ReviewTag_MissingTag_IsRejected()
    {
        var (matchId, _, _) = await NewReviewAsync();

        (await RawSql.RejectedAsync(() => InsertReviewTagAsync(matchId, int.MaxValue, "Manual"))).ShouldBe(RawSql.ConstraintViolation);
    }

    [Theory]
    [InlineData("PlayerRatings")]
    [InlineData("MatchMvps")]
    public async Task RatingOrMvp_ForAPlayerWithoutAppearance_IsRejected(string table)
    {
        // 名簿にいる選手でも、その試合の出場の記録がなければ入らない（ほかの選手の出場の記録はある）
        var (matchId, playerId, _) = await NewReviewAsync();
        var other = (await TestData.SaveFormerPlayersAsync(database, Position.Defender))[0].Value;
        await InsertAppearanceAsync(matchId, other);

        (await RawSql.RejectedAsync(() => table == "PlayerRatings" ? InsertRatingAsync(matchId, playerId) : InsertMvpAsync(matchId, playerId)))
            .ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public async Task SecondMvpForTheSameMatch_IsRejected()
    {
        var (matchId, playerId, _) = await NewReviewAsync();
        var other = (await TestData.SaveFormerPlayersAsync(database, Position.Defender))[0].Value;
        await InsertAppearanceAsync(matchId, playerId);
        await InsertAppearanceAsync(matchId, other);
        await InsertMvpAsync(matchId, playerId);

        (await RawSql.RejectedAsync(() => InsertMvpAsync(matchId, other))).ShouldBe(RawSql.DuplicateKeyInUniqueIndex);
    }

    [Fact]
    public async Task SamePlayerTagAndMvpInAnotherMatchsReview_AreAccepted()
    {
        // 主キーと一意の索引は、試合ごと（ほかの試合のレビューに、同じ選手、同じタグ、同じ MVP があってよい）
        var (first, playerId, tagId) = await NewReviewAsync();
        var (second, _, _) = await NewReviewAsync();

        foreach (var matchId in new[] { first, second })
        {
            await InsertAppearanceAsync(matchId, playerId);
            await InsertRatingAsync(matchId, playerId);
            await InsertMvpAsync(matchId, playerId);
            await InsertReviewTagAsync(matchId, tagId, "Manual");
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("manual")]
    [InlineData("Auto")]
    public async Task ReviewTag_SourceNotDefinedName_IsRejected(string source)
    {
        var (matchId, _, tagId) = await NewReviewAsync();

        (await RawSql.RejectedAsync(() => InsertReviewTagAsync(matchId, tagId, source))).ShouldBe(RawSql.ConstraintViolation);
    }

    [Theory]
    [InlineData("DELETE FROM Players WHERE Id = @player")]
    [InlineData("DELETE FROM Tags WHERE Id = @tag")]
    [InlineData("DELETE FROM MatchReviews WHERE MatchId = @match")]
    public async Task DeletingAReferencedRow_IsRejected(string delete)
    {
        // DB の外部キーは、どれもカスケードしない（EF Core の ClientCascade と ClientNoAction も、DB では NO ACTION）。
        // 試合への外部キーは、ほかの表（取得元の ID）も試合を指すので、ここでは確かめず、下のモデルの確かめで見る
        var (matchId, playerId, tagId) = await NewReviewAsync();
        await InsertAppearanceAsync(matchId, playerId);
        await InsertReviewTagAsync(matchId, tagId, "Manual");

        (await RawSql.RejectedAsync(() => RawSql.ExecuteAsync(
            database, delete, new SqlParameter("@match", matchId), new SqlParameter("@player", playerId), new SqlParameter("@tag", tagId))))
            .ShouldBe(RawSql.ConstraintViolation);
    }

    [Theory]
    [InlineData("PlayerRatings")]
    [InlineData("MatchMvps")]
    public async Task DeletingAnAppearanceWithRatingOrMvp_IsRejected(string table)
    {
        var (matchId, playerId, _) = await NewReviewAsync();
        await InsertAppearanceAsync(matchId, playerId);
        await (table == "PlayerRatings" ? InsertRatingAsync(matchId, playerId) : InsertMvpAsync(matchId, playerId));

        (await RawSql.RejectedAsync(() => RawSql.ExecuteAsync(
            database,
            "DELETE FROM PlayerAppearances WHERE MatchId = @match AND PlayerId = @player",
            new SqlParameter("@match", matchId),
            new SqlParameter("@player", playerId))))
            .ShouldBe(RawSql.ConstraintViolation);
    }

    [Fact]
    public void ForeignKeys_DoNotCascadeInTheDatabase()
    {
        // アプリは行を DB のカスケードで消さない（レビューの子の表は EF Core が消す。作業指示書の「レビューの子の表」）。DB にはつながない
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);
        var foreignKeys = db.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables.SelectMany(table => table.ForeignKeyConstraints).ToList();

        foreignKeys.ShouldNotBeEmpty();
        foreignKeys.ShouldAllBe(foreignKey => foreignKey.OnDeleteAction == ReferentialAction.NoAction || foreignKey.OnDeleteAction == ReferentialAction.Restrict);
    }

    [Fact]
    public void MemoColumn_HasNoIndex()
    {
        // メモの本文は私的な内容なので、索引を付けない（脅威モデルの T26）。DB にはつながない
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);
        var reviews = db.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables.Single(table => table.Name == "MatchReviews");

        reviews.Columns.ShouldContain(column => column.Name == "Memo");
        reviews.Indexes.ShouldNotContain(index => index.Columns.Any(column => column.Name == "Memo"));
    }

    // 新しい試合（終わったヴェルディの試合）と、在籍中でない選手と、戦術タグ
    private async Task<(int MatchId, int PlayerId, int TagId)> NewMatchPlayerAndTagAsync()
    {
        var (matchId, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward);
        var tags = await TestData.SaveTagsAsync(database, 1);
        return (matchId.Value, players[0].Value, tags[0].Value);
    }

    // 上に加えて、その試合のレビュー（子の表の行はなし）
    private async Task<(int MatchId, int PlayerId, int TagId)> NewReviewAsync()
    {
        var ids = await NewMatchPlayerAndTagAsync();
        await InsertReviewAsync(ids.MatchId);
        return ids;
    }

    private Task InsertReviewAsync(int matchId, string memo = "") =>
        RawSql.InsertAsync(database, "MatchReviews", new Dictionary<string, object?> { ["MatchId"] = matchId, ["Memo"] = memo });

    private Task InsertAppearanceAsync(int matchId, int playerId) =>
        RawSql.InsertAsync(database, "PlayerAppearances", new Dictionary<string, object?>
        {
            ["MatchId"] = matchId,
            ["PlayerId"] = playerId,
            ["Minutes"] = 90,
            ["Goals"] = 0,
            ["Assists"] = 0,
            ["YellowCards"] = 0,
            ["SentOff"] = false,
            ["OwnGoals"] = 0,
        });

    // 参考点と最終点は、採点の上限（10.0）でも入る（参考点のルール v1 は 9.0 までだが、列は採点の値をそのまま入れるので、採点の範囲が入る大きさにする）
    private Task InsertRatingAsync(int matchId, int playerId) =>
        RawSql.InsertAsync(database, "PlayerRatings", new Dictionary<string, object?>
        {
            ["MatchId"] = matchId,
            ["PlayerId"] = playerId,
            ["Reference"] = RatingScore.Max,
            ["Final"] = RatingScore.Max,
        });

    private Task InsertMvpAsync(int matchId, int playerId) =>
        RawSql.InsertAsync(database, "MatchMvps", new Dictionary<string, object?> { ["MatchId"] = matchId, ["PlayerId"] = playerId, ["IsManual"] = true });

    private Task InsertReviewTagAsync(int matchId, int tagId, string source) =>
        RawSql.InsertAsync(database, "ReviewTags", new Dictionary<string, object?> { ["MatchId"] = matchId, ["TagId"] = tagId, ["Source"] = source });

    private Task InsertStatsAsync(int matchId) =>
        RawSql.InsertAsync(database, "MatchStats", new Dictionary<string, object?> { ["MatchId"] = matchId, ["VerdyPossessionPercent"] = 55 });
}
