using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.MatchResults;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

namespace VerdyForecast.Infrastructure.IntegrationTests.MatchResults;

/// <summary>
/// 試合結果の取り込み（Application の ImportSeason）を、本物の DB で動かす。取得元と原本の保存は、作り物（4-2、4-3 で本物にする）。
/// 予定を取り込み、同じものをもう一度取り込むと「変わらない」、結果・日時・チーム名・中断が来ると「変わる」を、別のスコープで読み戻して確かめる。
/// </summary>
public class ImportSeasonTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    // 取り込む時刻（1試合目のキックオフのあと）
    private static readonly DateTimeOffset _now = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _firstKickoff = new(2026, 12, 5, 5, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _secondKickoff = new(2026, 12, 12, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImportTwiceThenWithChanges_SavesOnlyWhenChanged()
    {
        var source = new StubSource(TestData.NewSource());
        var verdy = source.Team("verdy", "ヴェルディ");
        var opponent = source.Team("opponent", "相手");
        var other = source.Team("other", "ほかのチーム");
        source.Matches.Add(source.Scheduled("match-1", _firstKickoff, verdy, opponent));
        source.Matches.Add(source.Scheduled("match-2", _secondKickoff, other, verdy));

        // 1回目: チーム3つと試合2つを足して、保存する
        var first = await ImportAsync(source);
        (first.Outcome, first.AddedTeams, first.AddedMatches).ShouldBe((StageOutcome.Changed, 3, 2));

        // 2回目: 同じデータなので、変わらない（保存もしない）
        var second = await ImportAsync(source);
        (second.Outcome, second.AddedTeams, second.AddedMatches, second.ChangedMatches).ShouldBe((StageOutcome.Unchanged, 0, 0, 0));

        // 3回目: 1試合目が 2-1 で終わり、2試合目が中断して日時が決め直され、チームの名前が変わった
        source.Matches.Clear();
        source.Matches.Add(source.Finished("match-1", _firstKickoff, verdy, opponent, 2, 1));
        source.Matches.Add(source.Suspended("match-2", _secondKickoff.AddDays(7), other with { Name = "ほかのチーム（新）" }, verdy));
        var third = await ImportAsync(source);
        (third.Outcome, third.ChangedMatches, third.RenamedTeams).ShouldBe((StageOutcome.Changed, 2, 1));

        // 別のスコープで読み戻す
        await using var scope = database.CreateScope();
        var matches = scope.ServiceProvider.GetRequiredService<IMatchRepository>();
        var teams = scope.ServiceProvider.GetRequiredService<ITeamRepository>();
        var finished = (await matches.FindByExternalIdAsync(source.MatchId("match-1"), Ct)).ShouldNotBeNull();
        (finished.Status, finished.Score).ShouldBe((MatchStatus.Finished, Score.Create(2, 1).Value));
        var suspended = (await matches.FindByExternalIdAsync(source.MatchId("match-2"), Ct)).ShouldNotBeNull();
        (suspended.WasSuspended, suspended.Kickoff).ShouldBe((true, KickoffTime.From(_secondKickoff.AddDays(7))));
        (await teams.FindByExternalIdAsync(other.Id, Ct)).ShouldNotBeNull().Name.ShouldBe(TestData.NameOf("ほかのチーム（新）"));
        (await scope.ServiceProvider.GetRequiredService<IFetchLogReader>().FindLastSuccessAsync(source.Name, Ct)).ShouldNotBeNull();
    }

    // 1回の取り込みを、1つのスコープで動かす（本番の入口と同じ）
    private async Task<SeasonImport> ImportAsync(StubSource source)
    {
        await using var scope = database.CreateScope();
        var services = scope.ServiceProvider;
        var import = new ImportSeason(
            source,
            new StubRawDataStore(),
            services.GetRequiredService<IFetchLog>(),
            services.GetRequiredService<IMatchRepository>(),
            services.GetRequiredService<ITeamRepository>(),
            services.GetRequiredService<IUnitOfWork>(),
            new MatchResultSourceSettings(source.Name),
            new FakeTimeProvider(_now));
        return await import.ExecuteAsync(TestData.Season, Ct);
    }

    /// <summary>取得元の作り物。形式を確かめた結果として、Matches をそのまま返す。</summary>
    private sealed class StubSource(string name) : IMatchResultSource
    {
        public string Name { get; } = name;

        public List<ExternalMatch> Matches { get; } = [];

        public ExternalId MatchId(string value) => new(Name, value);

        public ExternalTeam Team(string id, string teamName) => new(new ExternalId(Name, id), teamName);

        public ExternalMatch Scheduled(string id, DateTimeOffset kickoff, ExternalTeam home, ExternalTeam away) =>
            new(MatchId(id), TestData.Season.Value, kickoff, home, away, ExternalMatchStatus.Scheduled, null, null);

        public ExternalMatch Finished(string id, DateTimeOffset kickoff, ExternalTeam home, ExternalTeam away, int homeGoals, int awayGoals) =>
            new(MatchId(id), TestData.Season.Value, kickoff, home, away, ExternalMatchStatus.Finished, homeGoals, awayGoals);

        public ExternalMatch Suspended(string id, DateTimeOffset kickoff, ExternalTeam home, ExternalTeam away) =>
            new(MatchId(id), TestData.Season.Value, kickoff, home, away, ExternalMatchStatus.Suspended, null, null);

        public Task<Result<RawDocument>> FetchSeasonAsync(Season season, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new RawDocument(Name, Guid.NewGuid().ToString("N"), _now, "application/json", Encoding.UTF8.GetBytes("{}"))));

        public Task<Result<ParsedMatchResults>> ParseAsync(RawDocument document, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ParsedMatchResults([.. Matches], [])));
    }

    /// <summary>原本の保存の作り物（Blob は 4-2 で作る）。</summary>
    private sealed class StubRawDataStore : IRawDataStore
    {
        public Task<RawDataRecord> SaveAsync(RawDocument document, CancellationToken cancellationToken) =>
            Task.FromResult(new RawDataRecord(document.Source, "raw/" + document.FetchId + ".json", "0", document.FetchedAt));
    }
}
