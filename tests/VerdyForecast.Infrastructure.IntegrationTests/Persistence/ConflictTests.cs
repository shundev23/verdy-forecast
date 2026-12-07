using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 同時に保存したときにだけ起きる一意の違反を、PersistenceConflictException（409）にすること（作業指示書の「4-1b の方針で決めたこと」）。
/// アプリの決まり（RosterRule、TagNameRule、1試合に1つの予想）は、どちらの要求も「まだない」と見たあとに保存がぶつかると、DB の一意の索引と主キーで止まる。
/// 試合後のレビューの同時の保存は、MatchReviewConflictTests。処理済みのメッセージと、計算し直す記録（レーティング、答え合わせ）は、ModelConflictTests。
/// </summary>
public class ConflictTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ConflictConstraints_AreConstraintsOfTheModel()
    {
        // 409 にする制約は名前で選ぶので、名前を変えたら（変換が黙って効かなくなる前に）ここで落ちる。DB にはつながない
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);
        var tables = db.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables.ToList();
        var uniqueNames = tables.Select(table => table.PrimaryKey?.Name)
            .Concat(tables.SelectMany(table => table.UniqueConstraints.Select(constraint => constraint.Name)))
            .Concat(tables.SelectMany(table => table.Indexes.Where(index => index.IsUnique).Select(index => index.Name)))
            .OfType<string>()
            .ToList();

        ConflictConstraints.UniqueErrors.Keys.ShouldBeSubsetOf(uniqueNames);

        // 一意の違反の文から取り出せる名前は、主キー（PK_）と索引（IX_）だけ（EfUnitOfWork）。ほかの名前は、入れても変換が効かない
        ConflictConstraints.UniqueErrors.Keys.ShouldAllBe(name => name.StartsWith("PK_", StringComparison.Ordinal) || name.StartsWith("IX_", StringComparison.Ordinal));

        // 409 にする外部キーは、採点と MVP から出場の記録への外部キーのちょうど2つ（作業指示書の「4-1b の方針で決めたこと」の④）。
        // 選手・タグ・試合・レビューへの外部キーは、プログラムの誤りなので 500 のまま
        tables.SelectMany(table => table.ForeignKeyConstraints)
            .Where(foreignKey => foreignKey.PrincipalTable.Name == "PlayerAppearances")
            .Select(foreignKey => foreignKey.Name)
            .ShouldBe(ConflictConstraints.ForeignKeyErrors.Keys, ignoreOrder: true);
    }

    [Fact]
    public async Task SameActiveShirtNumberFromTwoScopes_SecondSaveIsShirtNumberTaken()
    {
        var shirtNumber = database.NextShirtNumber();
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await Players(first).AddAsync(Player.Register(TestData.NameOf("先の選手"), shirtNumber, Position.Forward), Ct);
        var late = Player.Register(TestData.NameOf("あとの選手"), shirtNumber, Position.Defender);
        await Players(second).AddAsync(late, Ct);

        await UnitOfWork(first).SaveChangesAsync(Ct);
        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(second).SaveChangesAsync(Ct));

        (conflict.Error, conflict.SqlErrorNumber).ShouldBe((PlayerErrors.ShirtNumberTaken, (int?)RawSql.DuplicateKeyInUniqueIndex));

        // 内側の例外（重複したキーの値が入る SQL Server の文）は持たない（脅威モデルの T26）
        conflict.InnerException.ShouldBeNull();
        await using var other = database.CreateScope();
        (await Players(other).FindAsync(late.Id, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task SameTagKindAndNameFromTwoScopes_SecondSaveIsNameTaken()
    {
        var name = TestData.NewTagName();
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await Tags(first).AddAsync(Tag.Create(name, TagKind.Bad, TagKeywords.None), Ct);
        var late = Tag.Create(name, TagKind.Bad, TagKeywords.None);
        await Tags(second).AddAsync(late, Ct);

        await UnitOfWork(first).SaveChangesAsync(Ct);
        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(second).SaveChangesAsync(Ct));

        (conflict.Error, conflict.SqlErrorNumber).ShouldBe((TagErrors.NameTaken, (int?)RawSql.DuplicateKeyInUniqueIndex));
        await using var other = database.CreateScope();
        (await Tags(other).FindAsync(late.Id, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task PredictionForTheSameMatchFromTwoScopes_SecondSaveIsChangeConflict()
    {
        var clock = new FakeTimeProvider(TestData.BeforeKickoff);
        var (matchId, verdy) = await TestData.SaveScheduledMatchAsync(database);
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        await AddPredictionAsync(first, matchId, verdy, TeamOutcome.Win, 1, 0, clock);
        await AddPredictionAsync(second, matchId, verdy, TeamOutcome.Loss, 0, 1, clock);

        await UnitOfWork(first).SaveChangesAsync(Ct);
        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() => UnitOfWork(second).SaveChangesAsync(Ct));

        (conflict.Error, conflict.SqlErrorNumber).ShouldBe((ApplicationErrors.ChangeConflict, (int?)RawSql.DuplicateKeyInUniqueConstraint));
        await using var other = database.CreateScope();
        (await other.ServiceProvider.GetRequiredService<IMyPredictionRepository>().FindByMatchAsync(matchId, Ct))
            .ShouldNotBeNull().Choice.ShouldBe(TeamOutcome.Win);
    }

    private static IPlayerRepository Players(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IPlayerRepository>();

    private static ITagRepository Tags(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ITagRepository>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private static async Task AddPredictionAsync(AsyncServiceScope scope, MatchId matchId, TeamId verdy, TeamOutcome choice, int goalsFor, int goalsAgainst, TimeProvider clock)
    {
        var match = (await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(matchId, Ct)).ShouldNotBeNull();
        var prediction = MyPrediction.Create(match, verdy, choice, TeamScore.Create(goalsFor, goalsAgainst).Value, null, clock).Value;
        await scope.ServiceProvider.GetRequiredService<IMyPredictionRepository>().AddAsync(prediction, Ct);
    }
}
