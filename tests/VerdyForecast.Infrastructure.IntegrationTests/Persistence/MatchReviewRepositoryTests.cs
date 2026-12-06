using Microsoft.Extensions.DependencyInjection;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.Persistence;

/// <summary>
/// 試合後のレビューのリポジトリが、3-1 のポートの約束を、本物の SQL Server で守るか。レビューを子の表（出場の記録、採点、MVP、戦術タグ、スタッツ）と
/// 一緒に、同じ値で読み戻すこと（作業指示書の「4-1b の方針で決めたこと」の 4-1b-2 への申し送り）、検索と一覧が、保存前に足したレビューも返すこと。
/// 選手は、在籍中の背番号の一意の索引にぶつからないように、在籍中でない選手を使う（レビューには、在籍中でない選手も入れられる）。
/// </summary>
public class MatchReviewRepositoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Saved_IsReadBackWithTheSameValues()
    {
        var (matchId, verdy, _) = await TestData.SaveFinishedVerdyMatchAsync(database, verdyGoals: 3, opponentGoals: 2);
        var players = await TestData.SaveFormerPlayersAsync(
            database, Position.Forward, Position.Defender, Position.Midfielder, Position.Goalkeeper, Position.Midfielder);
        var tags = await TestData.SaveTagsAsync(database, 2);
        MatchReview saved;
        await using (var scope = database.CreateScope())
        {
            saved = MatchReview.Start(matchId);

            // 出場の記録は、既定でない値（得点とアシスト、警告2枚と退場、オウンゴール）も入れる
            saved.RecordAppearance(Appearance(players[0], 90, goals: 2, assists: 1));
            saved.RecordAppearance(Appearance(players[1], 70, yellowCards: 2, sentOff: true, ownGoals: 1));
            saved.RecordAppearance(Appearance(players[2], 10));
            saved.RecordAppearance(Appearance(players[3], 5));
            saved.RecordAppearance(Appearance(players[4], 30, yellowCards: 1));

            // 採点の4つの形: 参考点と最終点（10.0 と 1.0）、参考点だけ、最終点だけ（0.5 刻みの 6.5）、どちらもない（採点の行がない）
            saved.RateFinal(players[0], Rating(10.0m)).IsSuccess.ShouldBeTrue();
            saved.RateFinal(players[2], Rating(6.5m)).IsSuccess.ShouldBeTrue();
            saved.RateFinal(players[4], Rating(1.0m)).IsSuccess.ShouldBeTrue();
            saved.RecalculateReferenceScores(await MatchAsync(scope, matchId), verdy, await RosterAsync(scope)).IsSuccess.ShouldBeTrue();

            saved.ChooseMvp(players[2]).IsSuccess.ShouldBeTrue();
            saved.AddTag(tags[0], TagSource.Suggested);
            saved.AddTag(tags[1], TagSource.Manual);
            saved.UpdateMemo(ReviewMemo.Create(LongestMemo()).Value);
            saved.UpdateStats(Stats(Team(55, 12, 5, 6, 200.000m, 999), Team(45, 0, 0, 0, 115.234m, 0)));
            await Reviews(scope).AddAsync(saved, Ct);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        // 前提: 採点の4つの形がそろっている
        saved.Ratings.Select(r => (r.PlayerId, r.Reference is null, r.Final is null)).ShouldBe(
            [(players[0], false, false), (players[1], false, true), (players[2], true, false), (players[4], false, false)],
            ignoreOrder: true);

        await using var other = database.CreateScope();
        ShouldHaveSameValues((await Reviews(other).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull(), saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stats_OneSideAllEmpty_IsReadBackAsEmpty(bool verdySideEmpty)
    {
        // 複合型の列がどれも NULL の側は、TeamMatchStats.Empty と同じ値に読み戻る（作業指示書の 4-1b-2 への申し送り）
        var (matchId, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var filled = Team(60, 10, 3, 4, 110.5m, 150);
        var stats = verdySideEmpty ? Stats(TeamMatchStats.Empty, filled) : Stats(filled, TeamMatchStats.Empty);
        await using (var scope = database.CreateScope())
        {
            var review = MatchReview.Start(matchId);
            review.UpdateStats(stats);
            await Reviews(scope).AddAsync(review, Ct);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var readBack = (await Reviews(other).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull().Stats.ShouldNotBeNull();
        readBack.ShouldBe(stats);
        (verdySideEmpty ? readBack.Verdy : readBack.Opponent).ShouldBe(TeamMatchStats.Empty);
    }

    [Fact]
    public async Task AddAsync_FindAndListReturnTheUnsavedReview()
    {
        var (matchId, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        await using var scope = database.CreateScope();
        var review = MatchReview.Start(matchId);

        await Reviews(scope).AddAsync(review, Ct);

        (await Reviews(scope).FindByMatchAsync(matchId, Ct)).ShouldBeSameAs(review);
        (await Reviews(scope).ListByMatchesAsync([matchId], Ct)).ShouldHaveSingleItem().ShouldBeSameAs(review);
    }

    [Fact]
    public async Task FindByMatchAsync_NoReview_ReturnsNull()
    {
        var (matchId, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        await using var scope = database.CreateScope();

        (await Reviews(scope).FindByMatchAsync(matchId, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task ListByMatchesAsync_ReturnsSavedAndUnsavedReviewsOfTheGivenMatchesOnly_WithTheirChildRows()
    {
        var (saved, verdy, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var (unsaved, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var (notAsked, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var (withoutReview, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward, Position.Midfielder);
        var tags = await TestData.SaveTagsAsync(database, 1);
        MatchReview expected;
        await using (var scope = database.CreateScope())
        {
            // MVP は自動で決める（最終点の高い選手）
            var roster = await RosterAsync(scope);
            expected = MatchReview.Start(saved);
            expected.RecordAppearance(Appearance(players[0], 90, goals: 1));
            expected.RecordAppearance(Appearance(players[1], 45));
            expected.RateFinal(players[0], Rating(7.5m)).IsSuccess.ShouldBeTrue();
            expected.RateFinal(players[1], Rating(6.0m)).IsSuccess.ShouldBeTrue();
            expected.RecalculateReferenceScores(await MatchAsync(scope, saved), verdy, roster).IsSuccess.ShouldBeTrue();
            expected.UpdateAutomaticMvp(roster).IsSuccess.ShouldBeTrue();
            expected.AddTag(tags[0], TagSource.Manual);
            expected.UpdateMemo(ReviewMemo.Create("一覧で読むメモ").Value);
            expected.UpdateStats(Stats(Team(50, 9, 4, 3, 109.875m, 130), Team(50, 7, 2, 5, 111m, 128)));
            await Reviews(scope).AddAsync(expected, Ct);
            await Reviews(scope).AddAsync(MatchReview.Start(notAsked), Ct);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        expected.Mvp.ShouldBe(new MvpSelection(players[0], IsManual: false));
        await using var other = database.CreateScope();
        var added = MatchReview.Start(unsaved);
        await Reviews(other).AddAsync(added, Ct);

        // 指定しない試合のレビューも、このスコープの変更の追跡に入れておく（追跡の中からも、指定の試合の分だけを返すこと）
        (await Reviews(other).FindByMatchAsync(notAsked, Ct)).ShouldNotBeNull();
        var listed = await Reviews(other).ListByMatchesAsync([saved, unsaved, withoutReview, saved], Ct);

        listed.Select(r => r.MatchId).ShouldBe([saved, unsaved], ignoreOrder: true);
        listed.ShouldContain(r => ReferenceEquals(r, added));

        // DB から読んだレビューは、子の表も一緒に読んである
        ShouldHaveSameValues(listed.Single(r => r.MatchId == saved), expected);
    }

    [Fact]
    public async Task ListByMatchesAsync_NoMatches_ReturnsEmpty()
    {
        await using var scope = database.CreateScope();

        (await Reviews(scope).ListByMatchesAsync([], Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ListByMatchesAsync_TrackedReview_KeepsItsUnsavedChanges_AndGetsNoRowsSavedAfterItWasRead()
    {
        // 追跡しているレビューは、DB から読み直さず、そのまま返す。読み直すと、読んだあとにほかの保存が足した子の表の行が、
        // Domain のメソッドを通らずにレビューに入る（作業指示書の「4-1b-2 で決めたこと」）
        var (matchId, _, _) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var tags = await TestData.SaveTagsAsync(database, 3);
        await using (var scope = database.CreateScope())
        {
            var review = MatchReview.Start(matchId);
            review.AddTag(tags[0], TagSource.Manual);
            review.AddTag(tags[1], TagSource.Suggested);
            await Reviews(scope).AddAsync(review, Ct);
            await UnitOfWork(scope).SaveChangesAsync(Ct);
        }

        await using var other = database.CreateScope();
        var tracked = (await Reviews(other).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
        tracked.RemoveTag(tags[0]);

        // 読んだあとに、別のスコープがタグを足して保存する
        await using (var later = database.CreateScope())
        {
            (await Reviews(later).FindByMatchAsync(matchId, Ct)).ShouldNotBeNull().AddTag(tags[2], TagSource.Manual);
            await UnitOfWork(later).SaveChangesAsync(Ct);
        }

        var listed = (await Reviews(other).ListByMatchesAsync([matchId], Ct)).ShouldHaveSingleItem();

        listed.ShouldBeSameAs(tracked);
        listed.Tags.ShouldBe([new ReviewTag(tags[1], TagSource.Suggested)]);
    }

    private static IMatchReviewRepository Reviews(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IMatchReviewRepository>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private static async Task<Match> MatchAsync(AsyncServiceScope scope, MatchId matchId) =>
        (await scope.ServiceProvider.GetRequiredService<IMatchRepository>().FindAsync(matchId, Ct)).ShouldNotBeNull();

    private static Task<IReadOnlyList<Player>> RosterAsync(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IPlayerRepository>().ListAsync(Ct);

    private static PlayerAppearance Appearance(
        PlayerId playerId, int minutes, int goals = 0, int assists = 0, int yellowCards = 0, bool sentOff = false, int ownGoals = 0) =>
        PlayerAppearance.Create(playerId, minutes, goals, assists, yellowCards, sentOff, ownGoals).Value;

    private static RatingScore Rating(decimal value) => RatingScore.Create(value).Value;

    private static TeamMatchStats Team(int? possession, int? shots, int? shotsOnTarget, int? cornerKicks, decimal? distanceKm, int? sprints) =>
        TeamMatchStats.Create(possession, shots, shotsOnTarget, cornerKicks, distanceKm, sprints).Value;

    private static MatchStats Stats(TeamMatchStats verdy, TeamMatchStats opponent) => MatchStats.Create(verdy, opponent).Value;

    // UTF-16 でちょうど2,000単位のメモ（日本語、BMP の外の文字（サロゲートペア）、前後の空白、改行（CRLF）を含む）
    private static string LongestMemo()
    {
        const string Head = " 前半は押し込んだ。\r\n後半は\U0001F600";
        const string Tail = "\U0001F3C6 終わり。 ";
        var memo = Head + new string('あ', ReviewMemo.MaxLength - Head.Length - Tail.Length) + Tail;
        memo.Length.ShouldBe(ReviewMemo.MaxLength);
        return memo;
    }

    // 読み戻したレビューが、保存したレビューと同じ値か（子の表の行の並びは決めないので、並びは見ない。採点は選手と組で比べる）
    private static void ShouldHaveSameValues(MatchReview actual, MatchReview expected)
    {
        actual.MatchId.ShouldBe(expected.MatchId);
        actual.Appearances.ShouldBe(expected.Appearances, ignoreOrder: true);
        actual.Ratings.ShouldBe(expected.Ratings, ignoreOrder: true);
        actual.Mvp.ShouldBe(expected.Mvp);
        actual.Tags.ShouldBe(expected.Tags, ignoreOrder: true);
        string.Equals(actual.Memo, expected.Memo, StringComparison.Ordinal).ShouldBeTrue("メモが同じ値で読み戻らない");
        actual.Stats.ShouldBe(expected.Stats);
    }
}
