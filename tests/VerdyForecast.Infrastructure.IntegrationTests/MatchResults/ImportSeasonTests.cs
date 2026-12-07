using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.MatchResults;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.IntegrationTests.TestSupport;
using VerdyForecast.Infrastructure.Persistence;

namespace VerdyForecast.Infrastructure.IntegrationTests.MatchResults;

/// <summary>
/// 試合結果の取り込み（Application の ImportSeason）を、本物の DB と Blob（Azurite）で動かす。取得元は作り物（TestSupport。4-3 で本物にする）。
/// 予定を取り込み、同じものをもう一度取り込むと「変わらない」、結果・日時・チーム名・中断が来ると「変わる」を、別のスコープで読み戻して確かめる。
/// </summary>
public class ImportSeasonTests(TestDatabase database, AzuriteStorage storage) : IClassFixture<TestDatabase>
{
    // 取り込む時刻（1試合目のキックオフのあと）
    private static readonly DateTimeOffset _now = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _firstKickoff = new(2026, 12, 5, 5, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _secondKickoff = new(2026, 12, 12, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImportTwiceThenWithChanges_SavesOnlyWhenChanged()
    {
        var source = new StubMatchResultSource(TestData.NewSource());
        var verdy = source.Team("verdy", "ヴェルディ");
        var opponent = source.Team("opponent", "相手");
        var other = source.Team("other", "ほかのチーム");
        source.Matches.Add(source.Scheduled("match-1", TestData.Season, _firstKickoff, verdy, opponent));
        source.Matches.Add(source.Scheduled("match-2", TestData.Season, _secondKickoff, other, verdy));

        // 1回目: チーム3つと試合2つを足して、保存する
        var first = await ImportAsync(source);
        (first.Outcome, first.AddedTeams, first.AddedMatches).ShouldBe((StageOutcome.Changed, 3, 2));

        // 2回目: 同じデータなので、変わらない（保存もしない）
        var second = await ImportAsync(source);
        (second.Outcome, second.AddedTeams, second.AddedMatches, second.ChangedMatches).ShouldBe((StageOutcome.Unchanged, 0, 0, 0));

        // 3回目: 1試合目が 2-1 で終わり、2試合目が中断して日時が決め直され、チームの名前が変わった
        source.Matches.Clear();
        source.Matches.Add(source.Finished("match-1", TestData.Season, _firstKickoff, verdy, opponent, 2, 1));
        source.Matches.Add(source.Suspended("match-2", TestData.Season, _secondKickoff.AddDays(7), other with { Name = "ほかのチーム（新）" }, verdy));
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

        // 取り込みのたびに、受け取った原本（作り物の取得元は "{}"）が Blob に残り、記録が足される（4-2a）
        var records = await scope.ServiceProvider.GetRequiredService<VerdyForecastDbContext>().RawDataRecords.AsNoTracking()
            .Where(r => r.Source == source.Name)
            .ToListAsync(Ct);
        records.Count.ShouldBe(3);
        records.ShouldAllBe(r => r.Sha256 == "44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a" && r.Length == 2);
        records.Select(r => r.Location).Distinct().Count().ShouldBe(3);
        foreach (var record in records)
        {
            record.Location.ShouldStartWith($"raw/{source.Name}/2026/12/10/");
            (await storage.RawContainer.GetBlobClient(record.Location["raw/".Length..]).DownloadContentAsync(Ct)).Value.Content.ToString().ShouldBe("{}");
        }
    }

    // 1回の取り込みを、1つのスコープで動かす（本番の入口と同じ）
    private async Task<SeasonImport> ImportAsync(StubMatchResultSource source)
    {
        await using var scope = database.CreateScope();
        var services = scope.ServiceProvider;
        var import = new ImportSeason(
            source,
            services.GetRequiredService<IRawDataStore>(),
            services.GetRequiredService<IFetchLog>(),
            services.GetRequiredService<IMatchRepository>(),
            services.GetRequiredService<ITeamRepository>(),
            services.GetRequiredService<IUnitOfWork>(),
            new MatchResultSourceSettings(source.Name),
            new FakeTimeProvider(_now));
        return await import.ExecuteAsync(TestData.Season, Ct);
    }
}
