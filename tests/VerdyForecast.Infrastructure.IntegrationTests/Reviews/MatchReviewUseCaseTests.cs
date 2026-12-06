using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.Reviews;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.Reviews;

/// <summary>
/// 試合後のレビューのユースケース（SaveMatchReview、GetMatchReview）を、本物の DB で動かす。1回の実行を1つのスコープで動かし（本番の入口と同じ）、
/// 別のスコープで読み戻して確かめる。SaveMatchReview は、保存のたびに出場の記録などを新しいインスタンスに差し替えるので、子の表の行が
/// レビューのとおりに足され、変わり、消えることと、同じ内容なら SQL を出さないことを見る（作業指示書の「4-1b の方針で決めたこと」の
/// 4-1b-2 への申し送り）。選手は、在籍中でない選手を使う。
/// </summary>
public class MatchReviewUseCaseTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static readonly DateTimeOffset _afterTheMatch = TestData.Kickoff.AddHours(3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateChangeAndResave_AreSavedWithAuditLogs()
    {
        // 監査ログ（脅威モデルの T14）: 作ったときは全部の項目、メモだけ直したときはメモだけ、同じ内容なら残さない
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward, Position.Midfielder);
        var tags = await TestData.SaveTagsAsync(database, 1);
        var clock = new FakeTimeProvider(_afterTheMatch);
        var created = Command(
            matchId,
            [Played(players[0], goals: 1), Played(players[1], minutes: 60)],
            [Final(players[0], 7.5m)],
            tags: [new ReviewTagInput(tags[0], TagSource.Manual)],
            memo: "メモ",
            stats: FullStats());

        (await SaveAsync(created, settings, clock)).Value.ShouldBe(SaveKind.Created);
        var createdAt = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromMinutes(10));
        (await SaveAsync(created with { Memo = "メモを直した" }, settings, clock)).Value.ShouldBe(SaveKind.Changed);
        var changedAt = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromMinutes(10));
        (await SaveAsync(created with { Memo = "メモを直した" }, settings, clock)).Value.ShouldBe(SaveKind.Unchanged);

        await using var reading = database.CreateScope();
        var audit = await AuditRowsAsync(reading, matchId);
        audit.Select(row => (row.OccurredAt, row.Target, row.Action)).ShouldBe(
        [
            (createdAt, AuditTarget.MatchReview, AuditAction.Created),
            (changedAt, AuditTarget.MatchReview, AuditAction.Changed),
        ]);
        audit[0].Items.ShouldBe(
            [AuditItem.Appearances, AuditItem.Ratings, AuditItem.Mvp, AuditItem.Tags, AuditItem.Memo, AuditItem.Stats], ignoreOrder: true);
        audit[1].Items.ShouldBe([AuditItem.Memo]);
    }

    [Fact]
    public async Task ResaveWithTheSameContent_WritesNothing_AndAMemoOnlyChangeWritesOneRow()
    {
        // 同じ内容の保存し直しでは、差し替えた子の表の行（同じキー）の、消すと足すが空の UPDATE にまとまり、SQL を出さない
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward, Position.Defender);
        var tags = await TestData.SaveTagsAsync(database, 1);
        var command = Command(
            matchId,
            [Played(players[0], goals: 1), Played(players[1], minutes: 10)],
            [Final(players[0], 8.0m), Final(players[1], 5.5m)],
            tags: [new ReviewTagInput(tags[0], TagSource.Suggested)],
            memo: "メモ",
            stats: FullStats());
        (await SaveAsync(command, settings)).Value.ShouldBe(SaveKind.Created);

        await using var scope = database.CreateScope();
        (await SaveInScopeAsync(scope, command, settings, new FakeTimeProvider(_afterTheMatch))).Value.ShouldBe(SaveKind.Unchanged);
        var db = scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>();

        (await db.SaveChangesAsync(Ct)).ShouldBe(0);

        var review = (await scope.ServiceProvider.GetRequiredService<IMatchReviewRepository>().FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
        review.UpdateMemo(ReviewMemo.Create("直したメモ").Value);
        (await db.SaveChangesAsync(Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Resave_ChildRowsFollowTheReview()
    {
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward, Position.Midfielder, Position.Defender);
        var tags = await TestData.SaveTagsAsync(database, 2);
        var first = Command(
            matchId,
            [Played(players[0], goals: 1), Played(players[1]), Played(players[2], minutes: 10)],
            [Final(players[0], 7.0m), Final(players[1], 6.0m), Final(players[2], 5.0m)],
            tags: [new ReviewTagInput(tags[0], TagSource.Manual), new ReviewTagInput(tags[1], TagSource.Suggested)],
            memo: "メモ",
            stats: FullStats());
        (await SaveAsync(first, settings)).Value.ShouldBe(SaveKind.Created);
        (await ReadAsync(matchId)).Mvp.ShouldBe(new MvpSelection(players[0], IsManual: false));

        // 出場の記録の値を変え、最終点だけの選手の最終点を消し（採点の行がなくなる）、同じ選手の MVP を手で選び直し、タグを1つ外し、スタッツの値を変える
        var changedStats = new MatchStatsInput(new TeamStatsInput(61, 13, 6, 7, 112.5m, 121), new TeamStatsInput(39, 8, 3, 2, 108.25m, 100));
        var second = first with
        {
            Appearances = [Played(players[0], minutes: 80, goals: 1), Played(players[1]), Played(players[2], minutes: 10)],
            FinalRatings = [Final(players[0], 7.0m), Final(players[1], 6.0m)],
            ManualMvp = players[0],
            Tags = [new ReviewTagInput(tags[0], TagSource.Manual)],
            Stats = changedStats,
        };
        (await SaveAsync(second, settings)).Value.ShouldBe(SaveKind.Changed);
        var afterSecond = await ReadAsync(matchId);
        afterSecond.Appearances.Single(a => a.PlayerId == players[0]).Minutes.ShouldBe(80);
        afterSecond.Ratings.Select(r => r.PlayerId).ShouldBe([players[0], players[1]], ignoreOrder: true);
        afterSecond.Mvp.ShouldBe(new MvpSelection(players[0], IsManual: true));
        afterSecond.Tags.ShouldBe([new ReviewTag(tags[0], TagSource.Manual)]);
        afterSecond.Stats.ShouldNotBeNull().Verdy.PossessionPercent.ShouldBe(61);
        (await RawSql.CountAsync(database, "PlayerRatings", matchId.Value)).ShouldBe(2);

        // 同じ選手の MVP を自動に戻し、スタッツをなくす（行が消える）
        var third = second with { ManualMvp = null, Stats = null };
        (await SaveAsync(third, settings)).Value.ShouldBe(SaveKind.Changed);
        var afterThird = await ReadAsync(matchId);
        afterThird.Mvp.ShouldBe(new MvpSelection(players[0], IsManual: false));
        afterThird.Stats.ShouldBeNull();
        (await RawSql.CountAsync(database, "MatchStats", matchId.Value)).ShouldBe(0);

        // 最終点をすべて消すと、MVP がいなくなる（行が消える）。どの項目も空のスタッツは、入れていないのと同じ（行を作らない）
        var fourth = third with { FinalRatings = [], Stats = new MatchStatsInput(EmptyTeamStats(), EmptyTeamStats()) };
        (await SaveAsync(fourth, settings)).Value.ShouldBe(SaveKind.Changed);
        (await ReadAsync(matchId)).Mvp.ShouldBeNull();
        (await RawSql.CountAsync(database, "MatchMvps", matchId.Value)).ShouldBe(0);
        (await RawSql.CountAsync(database, "MatchStats", matchId.Value)).ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavedWithoutStats_HasNoStatsRow(bool allEmptyStats)
    {
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var stats = allEmptyStats ? new MatchStatsInput(EmptyTeamStats(), EmptyTeamStats()) : null;

        (await SaveAsync(Command(matchId, [], [], memo: "スタッツなし", stats: stats), settings)).Value.ShouldBe(SaveKind.Created);

        (await ReadAsync(matchId)).Stats.ShouldBeNull();
        (await RawSql.CountAsync(database, "MatchStats", matchId.Value)).ShouldBe(0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RemoveTheMvpsAppearanceAndMakeAnotherPlayerMvp_InOneSave_IsSaved(bool newPlayer, bool manual)
    {
        // MatchMvps の主キーを試合だけにすると、この保存が外部キーの違反で失敗する（作業指示書の「4-1b の方針で決めたこと」の②）。
        // 次の MVP は、前から出場の記録がある選手か、この保存で足す選手で、手で選ぶか、自動で決まる（最終点がいちばん高い）
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward, Position.Midfielder, Position.Defender);
        var (previousMvp, existing, added) = (players[0], players[1], players[2]);
        (await SaveAsync(Command(matchId, [Played(previousMvp), Played(existing)], [Final(previousMvp, 8.0m), Final(existing, 6.0m)]), settings))
            .Value.ShouldBe(SaveKind.Created);
        (await ReadAsync(matchId)).Mvp.ShouldBe(new MvpSelection(previousMvp, IsManual: false));

        var next = newPlayer ? added : existing;
        AppearanceInput[] appearances = newPlayer ? [Played(existing), Played(added)] : [Played(existing)];
        FinalRatingInput[] finals = newPlayer ? [Final(existing, 6.0m), Final(added, 7.0m)] : [Final(existing, 6.0m)];
        (await SaveAsync(Command(matchId, appearances, finals, manualMvp: manual ? next : null), settings)).Value.ShouldBe(SaveKind.Changed);

        var saved = await ReadAsync(matchId);
        saved.Mvp.ShouldBe(new MvpSelection(next, manual));
        saved.Appearances.ShouldNotContain(a => a.PlayerId == previousMvp);
        saved.Ratings.ShouldNotContain(r => r.PlayerId == previousMvp);
    }

    [Fact]
    public async Task RemoveTheAppearanceOfAnMvpWithoutRatingAndMakeAnotherPlayerMvp_InOneSave_IsSaved()
    {
        // MVP の選手に採点の行がない形（出場15分未満で、最終点も付けていない選手を、手で MVP にしていた）
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward, Position.Midfielder);
        (await SaveAsync(Command(matchId, [Played(players[0], minutes: 10), Played(players[1])], [], manualMvp: players[0]), settings))
            .Value.ShouldBe(SaveKind.Created);
        (await ReadAsync(matchId)).Ratings.ShouldNotContain(r => r.PlayerId == players[0]);

        (await SaveAsync(Command(matchId, [Played(players[1])], [], manualMvp: players[1]), settings)).Value.ShouldBe(SaveKind.Changed);

        var saved = await ReadAsync(matchId);
        saved.Mvp.ShouldBe(new MvpSelection(players[1], IsManual: true));
        saved.Appearances.ShouldHaveSingleItem().PlayerId.ShouldBe(players[1]);
    }

    [Fact]
    public async Task GetThenSaveTheSameReview_IsUnchanged()
    {
        // 画面 S3 で読んだレビューを、そのまま送り直しても、何も変わらない（手で選んだ MVP、片側が空のスタッツ、使用中でなくしたタグ、在籍中でない選手）
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Goalkeeper, Position.Midfielder);
        var tags = await TestData.SaveTagsAsync(database, 2);
        var oneSideEmpty = new MatchStatsInput(EmptyTeamStats(), new TeamStatsInput(48, 9, 4, 3, 112.345m, 140));
        (await SaveAsync(
            Command(
                matchId,
                [Played(players[0]), Played(players[1], minutes: 30, assists: 1)],
                [Final(players[1], 6.5m)],
                manualMvp: players[0],
                tags: [new ReviewTagInput(tags[0], TagSource.Suggested), new ReviewTagInput(tags[1], TagSource.Manual)],
                memo: " 前後に空白のあるメモ\r\n",
                stats: oneSideEmpty),
            settings)).Value.ShouldBe(SaveKind.Created);
        await TestData.DeactivateTagAsync(database, tags[0]);

        var details = (await GetAsync(matchId, settings)).Value.Review.ShouldNotBeNull();
        var resent = new SaveMatchReviewCommand(
            matchId,
            [.. details.Appearances.Select(a => a.Appearance).Select(a =>
                new AppearanceInput(a.PlayerId, a.Minutes, a.Goals, a.Assists, a.YellowCards, a.SentOff, a.OwnGoals))],
            [.. details.Appearances.Where(a => a.Final is not null).Select(a => new FinalRatingInput(a.Appearance.PlayerId, a.Final!.Value))],
            details.Mvp is { IsManual: true } mvp ? mvp.PlayerId : null,
            [.. details.Tags.Select(t => new ReviewTagInput(t.TagId, t.Source))],
            details.Memo,
            details.Stats is { } stats ? new MatchStatsInput(Input(stats.Verdy), Input(stats.Opponent)) : null);

        (await SaveAsync(resent, settings)).Value.ShouldBe(SaveKind.Unchanged);
        await using var reading = database.CreateScope();
        (await AuditRowsAsync(reading, matchId)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task MvpAndRemovalOfThatPlayersAppearanceAtTheSameTime_SecondSaveIsConflictAndKeepsTheFirst()
    {
        // 2つの画面で同時に保存した（先の保存がある選手を MVP にし、あとの保存がその選手の出場の記録を消す）。あとの保存は 409 で、
        // DB は先の保存のまま、あとの保存の監査ログも残らない（作業指示書の「4-1b の方針で決めたこと」の④）
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var players = await TestData.SaveFormerPlayersAsync(database, Position.Forward, Position.Midfielder);
        var clock = new FakeTimeProvider(_afterTheMatch);
        var initial = Command(matchId, [Played(players[0]), Played(players[1])], [Final(players[0], 7.0m), Final(players[1], 6.0m)]);
        (await SaveAsync(initial, settings, clock)).Value.ShouldBe(SaveKind.Created);

        // あとの保存の画面は、先の保存の前にレビューを読んでいた（同じスコープの検索は、変更の追跡の中の古いレビューを返す）
        await using var late = database.CreateScope();
        (await late.ServiceProvider.GetRequiredService<IMatchReviewRepository>().FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
        clock.Advance(TimeSpan.FromMinutes(1));
        (await SaveAsync(initial with { ManualMvp = players[1] }, settings, clock)).Value.ShouldBe(SaveKind.Changed);
        clock.Advance(TimeSpan.FromMinutes(1));

        var conflict = await Should.ThrowAsync<PersistenceConflictException>(() =>
            SaveInScopeAsync(late, initial with { Appearances = [Played(players[0])], FinalRatings = [Final(players[0], 7.0m)] }, settings, clock));

        (conflict.Error, conflict.SqlErrorNumber).ShouldBe((ApplicationErrors.ChangeConflict, (int?)RawSql.ConstraintViolation));
        conflict.InnerException.ShouldBeNull();
        var kept = await ReadAsync(matchId);
        kept.Mvp.ShouldBe(new MvpSelection(players[1], IsManual: true));
        kept.Appearances.Select(a => a.PlayerId).ShouldBe([players[0], players[1]], ignoreOrder: true);
        await using var reading = database.CreateScope();
        (await AuditRowsAsync(reading, matchId)).Select(row => row.Action).ShouldBe([AuditAction.Created, AuditAction.Changed]);
    }

    [Fact]
    public async Task DifferentRowsChangedAtTheSameTime_BothChangesRemain()
    {
        // rowversion を付けないので、同じレビューを2つの画面で同時に保存しても、別の行の変更は混ざる（④。見つけないことを受け入れた）
        var (matchId, _, settings) = await TestData.SaveFinishedVerdyMatchAsync(database);
        var tags = await TestData.SaveTagsAsync(database, 1);
        var initial = Command(matchId, [], [], memo: "メモ");
        (await SaveAsync(initial, settings)).Value.ShouldBe(SaveKind.Created);

        await using var late = database.CreateScope();
        (await late.ServiceProvider.GetRequiredService<IMatchReviewRepository>().FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
        (await SaveAsync(initial with { Memo = "先の保存で直したメモ" }, settings)).Value.ShouldBe(SaveKind.Changed);
        (await SaveInScopeAsync(late, initial with { Tags = [new ReviewTagInput(tags[0], TagSource.Manual)] }, settings, new FakeTimeProvider(_afterTheMatch)))
            .Value.ShouldBe(SaveKind.Changed);

        var saved = await ReadAsync(matchId);
        saved.Memo.ShouldBe("先の保存で直したメモ");
        saved.Tags.ShouldBe([new ReviewTag(tags[0], TagSource.Manual)]);
    }

    private static SaveMatchReviewCommand Command(
        MatchId matchId,
        AppearanceInput[] appearances,
        FinalRatingInput[] finals,
        PlayerId? manualMvp = null,
        ReviewTagInput[]? tags = null,
        string? memo = null,
        MatchStatsInput? stats = null) =>
        new(matchId, appearances, finals, manualMvp, tags ?? [], memo, stats);

    private static AppearanceInput Played(PlayerId playerId, int minutes = 90, int goals = 0, int assists = 0) =>
        new(playerId, minutes, goals, assists, YellowCards: 0, SentOff: false, OwnGoals: 0);

    private static FinalRatingInput Final(PlayerId playerId, decimal score) => new(playerId, score);

    private static MatchStatsInput FullStats() =>
        new(new TeamStatsInput(55, 12, 5, 6, 110.5m, 120), new TeamStatsInput(45, 8, 3, 2, 108.25m, 100));

    private static TeamStatsInput EmptyTeamStats() => new(null, null, null, null, null, null);

    private static TeamStatsInput Input(TeamMatchStats stats) =>
        new(stats.PossessionPercent, stats.Shots, stats.ShotsOnTarget, stats.CornerKicks, stats.DistanceKm, stats.Sprints);

    // 1回の実行を、1つのスコープで動かす
    private async Task<Result<SaveKind>> SaveAsync(SaveMatchReviewCommand command, VerdyTeamSettings settings, TimeProvider? clock = null)
    {
        await using var scope = database.CreateScope();
        return await SaveInScopeAsync(scope, command, settings, clock ?? new FakeTimeProvider(_afterTheMatch));
    }

    private static Task<Result<SaveKind>> SaveInScopeAsync(AsyncServiceScope scope, SaveMatchReviewCommand command, VerdyTeamSettings settings, TimeProvider clock)
    {
        var services = scope.ServiceProvider;
        var useCase = new SaveMatchReview(
            services.GetRequiredService<IMatchRepository>(),
            services.GetRequiredService<ITeamRepository>(),
            services.GetRequiredService<IPlayerRepository>(),
            services.GetRequiredService<ITagRepository>(),
            services.GetRequiredService<IMatchReviewRepository>(),
            services.GetRequiredService<IAuditLog>(),
            services.GetRequiredService<IUnitOfWork>(),
            settings,
            clock);
        return useCase.ExecuteAsync(command, Ct);
    }

    private async Task<Result<MatchReviewView>> GetAsync(MatchId matchId, VerdyTeamSettings settings)
    {
        await using var scope = database.CreateScope();
        var services = scope.ServiceProvider;
        var useCase = new GetMatchReview(
            services.GetRequiredService<IMatchRepository>(),
            services.GetRequiredService<ITeamRepository>(),
            services.GetRequiredService<IPlayerRepository>(),
            services.GetRequiredService<ITagRepository>(),
            services.GetRequiredService<IMatchReviewRepository>(),
            settings);
        return await useCase.ExecuteAsync(matchId, Ct);
    }

    private async Task<MatchReview> ReadAsync(MatchId matchId)
    {
        await using var scope = database.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IMatchReviewRepository>().FindByMatchAsync(matchId, Ct)).ShouldNotBeNull();
    }

    private static async Task<List<SavedAuditRow>> AuditRowsAsync(AsyncServiceScope scope, MatchId matchId) =>
        await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().AuditLogs
            .AsNoTracking()
            .Where(row => row.MatchId == matchId)
            .OrderBy(row => row.OccurredAt)
            .Select(row => new SavedAuditRow(row.OccurredAt, row.Target, row.Action, row.Items.Select(item => item.Item).ToList()))
            .ToListAsync(Ct);

    private sealed record SavedAuditRow(DateTimeOffset OccurredAt, AuditTarget Target, AuditAction Action, List<AuditItem> Items);
}
