using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 試合後のレビューを2つのスコープで同時に保存したときに、ぶつかって起きる制約の違反を、PersistenceConflictException（409）にすること
/// （作業指示書の「4-1b の方針で決めたこと」の④と、「4-1b-2 で決めたこと」）。どのテストも、2つのスコープがどちらも相手の保存の前にレビューを読み、
/// 先の保存のあとに、あとの保存の目当ての1文だけが失敗するように準備する（ほかの文が先に失敗すると、別の違反を確かめてしまうため）。
/// 選手・タグ・試合への外部キーと CHECK の違反は、プログラムの誤りなので 500（DbUpdateException のまま）。
/// </summary>
public class MatchReviewConflictTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReviewForTheSameMatchFromTwoScopes_SecondSaveIsConflict()
    {
        var (matchId, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await Reviews(first).AddAsync(ReviewWithMemo(matchId, "先の保存"), Ct);
        await Reviews(second).AddAsync(ReviewWithMemo(matchId, "あとの保存"), Ct);

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.DuplicateKeyInUniqueConstraint);
        (await ReadAsync(matchId)).Memo.ShouldBe("先の保存");
    }

    [Fact]
    public async Task SameNewAppearanceFromTwoScopes_SecondSaveIsConflict()
    {
        var (matchId, _) = await SaveReviewAsync(appearances: 0);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).RecordAppearance(Appearance(players[0], minutes: 90));
        (await FindAsync(second, matchId)).RecordAppearance(Appearance(players[0], minutes: 80));

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.DuplicateKeyInUniqueConstraint);
        (await ReadAsync(matchId)).Appearances.ShouldHaveSingleItem().Minutes.ShouldBe(90);
    }

    [Fact]
    public async Task FinalForAPlayerWithoutRatingFromTwoScopes_SecondSaveIsConflict()
    {
        var (matchId, players) = await SaveReviewAsync(appearances: 1);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).RateFinal(players[0], Rating(7.0m)).IsSuccess.ShouldBeTrue();
        (await FindAsync(second, matchId)).RateFinal(players[0], Rating(5.0m)).IsSuccess.ShouldBeTrue();

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.DuplicateKeyInUniqueConstraint);
        (await ReadAsync(matchId)).Ratings.ShouldHaveSingleItem().Final.ShouldBe(Rating(7.0m));
    }

    [Fact]
    public async Task SameTagFromTwoScopes_SecondSaveIsConflict()
    {
        var (matchId, _) = await SaveReviewAsync(appearances: 0);
        var tags = await TestData.SaveTagsAsync(database, 1);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).AddTag(tags[0], TagSource.Suggested);
        (await FindAsync(second, matchId)).AddTag(tags[0], TagSource.Manual);

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.DuplicateKeyInUniqueConstraint);
        (await ReadAsync(matchId)).Tags.ShouldBe([new ReviewTag(tags[0], TagSource.Suggested)]);
    }

    [Fact]
    public async Task StatsForAReviewWithoutStatsFromTwoScopes_SecondSaveIsConflict()
    {
        var (matchId, _) = await SaveReviewAsync(appearances: 0);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        var firstStats = Stats(possession: 60);
        (await FindAsync(first, matchId)).UpdateStats(firstStats);
        (await FindAsync(second, matchId)).UpdateStats(Stats(possession: 40));

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.DuplicateKeyInUniqueConstraint);
        (await ReadAsync(matchId)).Stats.ShouldBe(firstStats);
    }

    [Fact]
    public async Task DifferentMvpsFromTwoScopes_SecondSaveIsConflict()
    {
        // MVP は1試合に1人（MatchReviews との1対1で付く一意の索引。作業指示書の「4-1b-2 で決めたこと」）
        var (matchId, players) = await SaveReviewAsync(appearances: 2);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).ChooseMvp(players[0]).IsSuccess.ShouldBeTrue();
        (await FindAsync(second, matchId)).ChooseMvp(players[1]).IsSuccess.ShouldBeTrue();

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.DuplicateKeyInUniqueIndex);
        (await ReadAsync(matchId)).Mvp.ShouldBe(new MvpSelection(players[0], IsManual: true));
    }

    [Fact]
    public async Task SameMvpFromTwoScopes_SecondSaveIsConflict()
    {
        // 同じ選手なら、主キー（試合と選手）と、1試合に1人の一意の索引の両方に違反する。SQL Server は主キーを先に確かめる
        var (matchId, players) = await SaveReviewAsync(appearances: 1);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).ChooseMvp(players[0]).IsSuccess.ShouldBeTrue();
        (await FindAsync(second, matchId)).ChooseMvp(players[0]).IsSuccess.ShouldBeTrue();

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.DuplicateKeyInUniqueConstraint);
        (await ReadAsync(matchId)).Mvp.ShouldBe(new MvpSelection(players[0], IsManual: true));
    }

    [Fact]
    public async Task FinalAfterTheAppearanceWasRemoved_IsConflict()
    {
        // 採点から出場の記録への外部キー（INSERT の側）。先の保存がその選手の出場の記録を消し、あとの保存がその選手の採点を足す
        var (matchId, players) = await SaveReviewAsync(appearances: 2);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).RemoveAppearance(players[0]);
        (await FindAsync(second, matchId)).RateFinal(players[0], Rating(6.0m)).IsSuccess.ShouldBeTrue();

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.ConstraintViolation);
        var kept = await ReadAsync(matchId);
        kept.Appearances.ShouldHaveSingleItem().PlayerId.ShouldBe(players[1]);
        kept.Ratings.ShouldBeEmpty();
    }

    [Fact]
    public async Task AppearanceRemovedAfterAFinalWasAdded_IsConflict()
    {
        // 採点から出場の記録への外部キー（DELETE の側）。先の保存がその選手の採点を足し、あとの保存がその選手の出場の記録を消す
        var (matchId, players) = await SaveReviewAsync(appearances: 2);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).RateFinal(players[0], Rating(6.0m)).IsSuccess.ShouldBeTrue();
        (await FindAsync(second, matchId)).RemoveAppearance(players[0]);

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.ConstraintViolation);
        var kept = await ReadAsync(matchId);
        kept.Appearances.Count.ShouldBe(2);
        kept.Ratings.ShouldHaveSingleItem().PlayerId.ShouldBe(players[0]);
    }

    [Fact]
    public async Task MvpAfterTheAppearanceWasRemoved_IsConflict()
    {
        // MVP から出場の記録への外部キー（INSERT の側）
        var (matchId, players) = await SaveReviewAsync(appearances: 2);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).RemoveAppearance(players[0]);
        (await FindAsync(second, matchId)).ChooseMvp(players[0]).IsSuccess.ShouldBeTrue();

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.ConstraintViolation);
        var kept = await ReadAsync(matchId);
        kept.Appearances.ShouldHaveSingleItem().PlayerId.ShouldBe(players[1]);
        kept.Mvp.ShouldBeNull();
    }

    [Fact]
    public async Task AppearanceRemovedAfterTheMvpWasChosen_IsConflict()
    {
        // MVP から出場の記録への外部キー（DELETE の側）
        var (matchId, players) = await SaveReviewAsync(appearances: 2);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).ChooseMvp(players[0]).IsSuccess.ShouldBeTrue();
        (await FindAsync(second, matchId)).RemoveAppearance(players[0]);

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, RawSql.ConstraintViolation);
        var kept = await ReadAsync(matchId);
        kept.Appearances.Count.ShouldBe(2);
        kept.Mvp.ShouldBe(new MvpSelection(players[0], IsManual: true));
    }

    [Fact]
    public async Task AppearanceChangedAfterItWasRemoved_IsConflict()
    {
        // rowversion のない子の表でも、片方が消した行をもう片方が変えると、0行の UPDATE（DbUpdateConcurrencyException）で 409 になる
        // （④の「同じ行の変更は後の保存が勝つ」の例外）
        var (matchId, players) = await SaveReviewAsync(appearances: 2);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        (await FindAsync(first, matchId)).RemoveAppearance(players[0]);
        (await FindAsync(second, matchId)).RecordAppearance(Appearance(players[0], minutes: 45));

        await UnitOfWork(first).SaveChangesAsync(Ct);

        await ShouldBeConflictAsync(second, sqlErrorNumber: null);
        (await ReadAsync(matchId)).Appearances.ShouldHaveSingleItem().PlayerId.ShouldBe(players[1]);
    }

    [Fact]
    public async Task MissingMatch_StaysDbUpdateException()
    {
        await using var scope = database.CreateScope();
        await Reviews(scope).AddAsync(MatchReview.Start(new MatchId(int.MaxValue)), Ct);

        await ShouldStayDbUpdateExceptionAsync(scope);
    }

    [Fact]
    public async Task MissingPlayer_StaysDbUpdateException()
    {
        var (matchId, _) = await SaveReviewAsync(appearances: 0);
        await using var scope = database.CreateScope();
        (await FindAsync(scope, matchId)).RecordAppearance(Appearance(new PlayerId(int.MaxValue), minutes: 90));

        await ShouldStayDbUpdateExceptionAsync(scope);
    }

    [Fact]
    public async Task MissingTag_StaysDbUpdateException()
    {
        var (matchId, _) = await SaveReviewAsync(appearances: 0);
        await using var scope = database.CreateScope();
        (await FindAsync(scope, matchId)).AddTag(new TagId(int.MaxValue), TagSource.Manual);

        await ShouldStayDbUpdateExceptionAsync(scope);
    }

    [Fact]
    public async Task TagSourceNotDefined_StaysDbUpdateException()
    {
        // CHECK の違反も 547 だが、制約の名前（CK_）が二重引用符の外部キーの名前（FK_）ではないので、409 にしない。
        // Domain は定義されていない選び方を断るので、変更の追跡から直接変える
        var (matchId, _) = await SaveReviewAsync(appearances: 0);
        var tags = await TestData.SaveTagsAsync(database, 1);
        await using (var scope = database.CreateScope())
        {
            (await FindAsync(scope, matchId)).AddTag(tags[0], TagSource.Manual);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var tag = (await FindAsync(other, matchId)).Tags.ShouldHaveSingleItem();
        other.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().Entry(tag).Property(t => t.Source).CurrentValue = (TagSource)99;

        await ShouldStayDbUpdateExceptionAsync(other);
    }

    private static IMatchReviewRepository Reviews(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IMatchReviewRepository>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private static async Task<MatchReview> FindAsync(AsyncServiceScope scope, MatchId matchId) =>
        (await Reviews(scope).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();

    private static PlayerAppearance Appearance(PlayerId playerId, int minutes) => PlayerAppearance.Create(playerId, minutes, 0, 0, 0, false, 0).Value;

    private static RatingScore Rating(decimal value) => RatingScore.Create(value).Value;

    private static MatchStats Stats(int possession) =>
        MatchStats.Create(TeamMatchStats.Create(possession, null, null, null, null, null).Value, TeamMatchStats.Empty).Value;

    private static MatchReview ReviewWithMemo(MatchId matchId, string memo)
    {
        var review = MatchReview.Start(matchId);
        review.UpdateMemo(ReviewMemo.Create(memo).Value);
        return review;
    }

    // 新しい試合に、レビュー（指定の数の選手の出場の記録だけ。採点と MVP はなし）を保存する
    private async Task<(MatchId MatchId, PlayerId[] Players)> SaveReviewAsync(int appearances)
    {
        var (matchId, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, [.. Enumerable.Repeat(Position.Midfielder, appearances)]);
        await using var scope = database.CreateScope();
        var review = MatchReview.Start(matchId);
        foreach (var player in players)
        {
            review.RecordAppearance(Appearance(player, minutes: 90));
        }

        await Reviews(scope).AddAsync(review, Ct);
        await UnitOfWork(scope).SaveChangesAsync(Ct);
        return (matchId, players);
    }

    private async Task<MatchReview> ReadAsync(MatchId matchId)
    {
        await using var scope = database.CreateScope();
        return await FindAsync(scope, matchId);
    }

    // あとの保存が 409（change.conflict）になり、内側の例外（値の入る SQL Server の文）を持たないこと（脅威モデルの T26）
    private static async Task ShouldBeConflictAsync(AsyncServiceScope scope, int? sqlErrorNumber)
    {
        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(scope).SaveChangesAsync(Ct));

        (conflict.Error, conflict.SqlErrorNumber).ShouldBe((ApplicationErrors.ChangeConflict, sqlErrorNumber));
        conflict.InnerException.ShouldBeNull();
    }

    private static async Task ShouldStayDbUpdateExceptionAsync(AsyncServiceScope scope)
    {
        var exception = await Should.ThrowAsync<DbUpdateException>(() => UnitOfWork(scope).SaveChangesAsync(Ct));

        exception.ShouldNotBeOfType<DbUpdateConcurrencyException>();
    }
}
