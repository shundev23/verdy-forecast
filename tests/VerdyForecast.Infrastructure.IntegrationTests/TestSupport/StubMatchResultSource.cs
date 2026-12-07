using System.Text;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Infrastructure.IntegrationTests.TestSupport;

/// <summary>
/// 取得元の作り物（本物は 4-3 で作る）。形式を確かめた結果として、Matches のうち、頼まれたシーズンの試合をそのまま返す。
/// 取得元を呼ばないはずのテストでは、<see cref="FailIfCalled"/> にする（呼ばれたら例外）。
/// </summary>
internal sealed class StubMatchResultSource(string name) : IMatchResultSource
{
    // 受け取ったときの日時（原本の記録に入る。取り込みの結果には使われない）
    private static readonly DateTimeOffset _fetchedAt = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

    private string? _requestedSeason;

    public string Name { get; } = name;

    public List<ExternalMatch> Matches { get; } = [];

    /// <summary>呼ばれたら例外にする（取得元を呼ばないことを確かめるため）。</summary>
    public bool FailIfCalled { get; init; }

    public ExternalId MatchId(string value) => new(Name, value);

    public ExternalTeam Team(string id, string teamName) => new(new ExternalId(Name, id), teamName);

    public ExternalMatch Scheduled(string id, Season season, DateTimeOffset kickoff, ExternalTeam home, ExternalTeam away) =>
        new(MatchId(id), season.Value, kickoff, home, away, ExternalMatchStatus.Scheduled, null, null);

    public ExternalMatch Finished(string id, Season season, DateTimeOffset kickoff, ExternalTeam home, ExternalTeam away, int homeGoals, int awayGoals) =>
        new(MatchId(id), season.Value, kickoff, home, away, ExternalMatchStatus.Finished, homeGoals, awayGoals);

    public ExternalMatch Suspended(string id, Season season, DateTimeOffset kickoff, ExternalTeam home, ExternalTeam away) =>
        new(MatchId(id), season.Value, kickoff, home, away, ExternalMatchStatus.Suspended, null, null);

    public Task<Result<RawDocument>> FetchSeasonAsync(Season season, CancellationToken cancellationToken)
    {
        if (FailIfCalled)
        {
            throw new InvalidOperationException("取得元を呼ばないはずのテストで、取得元が呼ばれました。");
        }

        _requestedSeason = season.Value;
        return Task.FromResult(Result.Success(new RawDocument(Name, Guid.NewGuid().ToString("N"), _fetchedAt, "application/json", Encoding.UTF8.GetBytes("{}"))));
    }

    public Task<Result<ParsedMatchResults>> ParseAsync(RawDocument document, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(new ParsedMatchResults([.. Matches.Where(m => m.Season == _requestedSeason)], [])));
}

/// <summary>原本の保存の作り物（Blob は 4-2 で作る）。</summary>
internal sealed class StubRawDataStore : IRawDataStore
{
    public Task<RawDataRecord> SaveAsync(RawDocument document, CancellationToken cancellationToken) =>
        Task.FromResult(new RawDataRecord(document.Source, "raw/" + document.FetchId + ".json", "0", document.FetchedAt));
}
