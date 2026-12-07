using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Domain.Teams;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// レーティングの記録のリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか（作業指示書の「4-1c で決めたこと」）。
/// double を丸めずに保存して同じビットで読み戻すこと（計算し直した値と比べて「変わらない」にするため）、並びの順（キックオフの順で、
/// 同じなら試合の ID の順）、置き換え（消す・変える・足す。同じスコープで2回。空）、ほかのバージョンの記録を変えないことを確かめる。
/// </summary>
public class TeamRatingRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Replaced_IsReadBackWithTheSameValues()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff, TestData.Kickoff.AddDays(7));
        RatingChange[] changes =
        [
            Change(matches[0], TestData.Kickoff, home, away, 1500, 1500.0 + (1.0 / 3.0), 1500, 1500.0 - (1.0 / 3.0)),
            Change(matches[1], TestData.Kickoff.AddDays(7), home, away, 1500.0 + (1.0 / 3.0), 1488.25, 1500.0 - (1.0 / 3.0), Math.BitIncrement(1511.75)),
        ];
        await ReplaceAndSaveAsync(version, changes);

        await using var scope = database.CreateScope();

        (await TeamRatings(scope).ListAsync(version, Ct)).ShouldMatch(changes);
    }

    [Fact]
    public async Task ListAsync_ReturnsInKickoffThenMatchIdOrder_BeforeAndAfterSavingAndAfterReplacingAgain()
    {
        // 試合の ID の順（足した順）は 0, 1, 2。キックオフは 1 と 2 が同じで、0 より前。置き換えには、どの順とも違う順で渡す
        var later = TestData.Kickoff.AddDays(7);
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, later, TestData.Kickoff, TestData.Kickoff);
        var first = Change(matches[0], later, home, away, 1, 2, 3, 4);
        var second = Change(matches[1], TestData.Kickoff, home, away, 5, 6, 7, 8);
        var third = Change(matches[2], TestData.Kickoff, home, away, 9, 10, 11, 12);
        await using (var scope = database.CreateScope())
        {
            await TeamRatings(scope).ReplaceAllAsync(version, [third, first, second], Ct);

            (await TeamRatings(scope).ListAsync(version, Ct)).ShouldMatch([second, third, first]);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using (var scope = database.CreateScope())
        {
            (await TeamRatings(scope).ListAsync(version, Ct)).ShouldMatch([second, third, first]);
            var changedSecond = second with { Home = second.Home with { After = 6.5 } };
            await TeamRatings(scope).ReplaceAllAsync(version, [first, third, changedSecond], Ct);

            (await TeamRatings(scope).ListAsync(version, Ct)).ShouldMatch([changedSecond, third, first]);
        }
    }

    [Fact]
    public async Task ReplaceAllAsync_InAFreshScope_DeletesChangesAndAddsRows()
    {
        // 置き換えの前に一覧を読まなくても、そのバージョンの行を読み込んでから置き換える
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff, TestData.Kickoff.AddDays(7), TestData.Kickoff.AddDays(14));
        await ReplaceAndSaveAsync(version, [Change(matches[0], TestData.Kickoff, home, away, 1, 2, 3, 4), Change(matches[1], TestData.Kickoff.AddDays(7), home, away, 5, 6, 7, 8)]);
        RatingChange[] replacement =
        [
            Change(matches[1], TestData.Kickoff.AddDays(7), home, away, 5, 6.5, 7, 7.5),
            Change(matches[2], TestData.Kickoff.AddDays(14), home, away, 9, 10, 11, 12),
        ];

        await ReplaceAndSaveAsync(version, replacement);

        await using var scope = database.CreateScope();
        (await TeamRatings(scope).ListAsync(version, Ct)).ShouldMatch(replacement);
    }

    [Fact]
    public async Task ReplaceAllAsync_TwiceInOneScope_KeepsOnlyTheSecond()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff, TestData.Kickoff.AddDays(7));
        await ReplaceAndSaveAsync(version, [Change(matches[0], TestData.Kickoff, home, away, 1, 2, 3, 4)]);
        RatingChange[] second = [Change(matches[1], TestData.Kickoff.AddDays(7), home, away, 5, 6, 7, 8)];
        await using (var scope = database.CreateScope())
        {
            await TeamRatings(scope).ReplaceAllAsync(version, [Change(matches[0], TestData.Kickoff, home, away, 1, 2.5, 3, 3.5), Change(matches[1], TestData.Kickoff.AddDays(7), home, away, 1, 1, 1, 1)], Ct);
            await TeamRatings(scope).ReplaceAllAsync(version, second, Ct);

            (await TeamRatings(scope).ListAsync(version, Ct)).ShouldMatch(second);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        (await TeamRatings(other).ListAsync(version, Ct)).ShouldMatch(second);
    }

    [Fact]
    public async Task ReplaceAllAsync_WithNoChanges_DeletesTheRowsOfTheVersion()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        await ReplaceAndSaveAsync(version, [Change(matches[0], TestData.Kickoff, home, away, 1, 2, 3, 4)]);

        await ReplaceAndSaveAsync(version, []);

        await using var scope = database.CreateScope();
        (await TeamRatings(scope).ListAsync(version, Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ReplaceAllAsync_OfOneVersion_LeavesAnotherTrackedVersionAlone()
    {
        var replaced = await ModelData.InsertNewVersionAsync(database);
        var untouched = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        var kept = Change(matches[0], TestData.Kickoff, home, away, 1, 2, 3, 4);
        await ReplaceAndSaveAsync(replaced, [kept]);
        await ReplaceAndSaveAsync(untouched, [kept]);

        // もう1つのバージョンの行を、変更の追跡に入れておく
        await using (var scope = database.CreateScope())
        {
            (await TeamRatings(scope).ListAsync(untouched, Ct)).Count.ShouldBe(1);
            await TeamRatings(scope).ReplaceAllAsync(replaced, [], Ct);

            (await TeamRatings(scope).ListAsync(untouched, Ct)).ShouldMatch([kept]);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        (await TeamRatings(other).ListAsync(replaced, Ct)).ShouldBeEmpty();
        (await TeamRatings(other).ListAsync(untouched, Ct)).ShouldMatch([kept]);
    }

    [Fact]
    public async Task ReplaceAllAsync_WithTheSameValues_WritesNothing()
    {
        // 同じキーの「消して足す」は、変わった列だけの UPDATE になり、同じ値なら何も送らない
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        RatingChange[] changes = [Change(matches[0], TestData.Kickoff, home, away, 1, 2, 3, 4)];
        await ReplaceAndSaveAsync(version, changes);
        await using var scope = database.CreateScope();

        await TeamRatings(scope).ReplaceAllAsync(version, changes, Ct);

        (await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().SaveChangesAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task ReplaceAllAsync_WithANullChange_ThrowsBeforeChangingAnything()
    {
        var version = await ModelData.InsertNewVersionAsync(database);
        var (home, away, matches) = await ModelData.SaveMatchesAsync(database, TestData.Kickoff);
        RatingChange[] stored = [Change(matches[0], TestData.Kickoff, home, away, 1, 2, 3, 4)];
        await ReplaceAndSaveAsync(version, stored);
        await using var scope = database.CreateScope();

        var exception = await Should.ThrowAsync<ArgumentException>(() => TeamRatings(scope).ReplaceAllAsync(version, [null!], Ct));

        exception.ParamName.ShouldBe("changes");
        (await TeamRatings(scope).ListAsync(version, Ct)).ShouldMatch(stored);
    }

    private static ITeamRatingRepository TeamRatings(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ITeamRatingRepository>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private static RatingChange Change(
        MatchId matchId,
        DateTimeOffset kickoff,
        TeamId home,
        TeamId away,
        double homeBefore,
        double homeAfter,
        double awayBefore,
        double awayAfter) =>
        new(matchId, KickoffTime.From(kickoff), new TeamRatingChange(home, homeBefore, homeAfter), new TeamRatingChange(away, awayBefore, awayAfter));

    private async Task ReplaceAndSaveAsync(Name version, IReadOnlyList<RatingChange> changes)
    {
        await using var scope = database.CreateScope();
        await TeamRatings(scope).ReplaceAllAsync(version, changes, Ct);
        await UnitOfWork(scope).SaveChangesAsync(Ct);
    }
}
