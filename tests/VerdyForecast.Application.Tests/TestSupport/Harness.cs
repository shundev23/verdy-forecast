using Microsoft.Extensions.Time.Testing;
using VerdyForecast.Application.Common;
using VerdyForecast.Application.DataStatus;
using VerdyForecast.Application.Evaluation;
using VerdyForecast.Application.Forecasts;
using VerdyForecast.Application.Home;
using VerdyForecast.Application.Masters;
using VerdyForecast.Application.MatchList;
using VerdyForecast.Application.MatchResults;
using VerdyForecast.Application.Ports;
using VerdyForecast.Application.PostMatch;
using VerdyForecast.Application.Predictions;
using VerdyForecast.Application.Ratings;
using VerdyForecast.Application.Reviews;
using VerdyForecast.Application.Snapshots;
using VerdyForecast.Application.Tags;
using VerdyForecast.Application.Tests.Fakes;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Tests.TestSupport;

/// <summary>
/// ユースケースのテストの準備。ポートのフェイクをまとめて持ち、ユースケースを作る。
/// チームは、ヴェルディ（ID 1）と相手（ID 2）とほかのチーム（ID 3）を登録済みにする。時計は、試合のキックオフの1日前から始める。
/// </summary>
internal sealed class Harness
{
    public static readonly ExternalId VerdyExternalId = new("test-source", "team-verdy");
    public static readonly TeamId Verdy = new(1);
    public static readonly TeamId Opponent = new(2);
    public static readonly TeamId OtherTeam = new(3);
    public static readonly MatchId MatchId = new(10);

    /// <summary>試合のキックオフ（2026年12月5日 05:00 UTC）。</summary>
    public static readonly DateTimeOffset Kickoff = new(2026, 12, 5, 5, 0, 0, TimeSpan.Zero);

    public Harness(bool registerVerdy = true)
    {
        Source = new(Calls, Clock);
        RawData = new(Calls);
        FetchLog = new(Calls);
        ProcessedMessages = new(Database);
        Publisher = new(Database);
        Matches = new(Database);
        Teams = new(Database);
        Players = new(Database);
        Tags = new(Database);
        Predictions = new(Database);
        Reviews = new(Database);
        AuditLog = new(Database);
        Forecasts = new(Database);
        TeamRatings = new(Database);
        Evaluations = new(Database);

        if (registerVerdy)
        {
            Teams.Seed(Team.Create(Make.NameOf("ヴェルディ")).WithId(Verdy.Value), VerdyExternalId);
        }

        Teams.Seed(Team.Create(Make.NameOf("相手のチーム")).WithId(Opponent.Value), new ExternalId("test-source", "team-opponent"));
        Teams.Seed(Team.Create(Make.NameOf("ほかのチーム")).WithId(OtherTeam.Value), new ExternalId("test-source", "team-other"));
    }

    public FakeDatabase Database { get; } = new();

    public FakeMatchRepository Matches { get; }

    public FakeTeamRepository Teams { get; }

    public FakePlayerRepository Players { get; }

    public FakeTagRepository Tags { get; }

    public FakeMyPredictionRepository Predictions { get; }

    public FakeMatchReviewRepository Reviews { get; }

    public FakeAuditLog AuditLog { get; }

    public FakeTagSuggester Suggester { get; } = new();

    public FakeForecastRepository Forecasts { get; }

    public FakeModelVersionRepository ModelVersions { get; } = new();

    public FakeTeamRatingRepository TeamRatings { get; }

    public FakeEvaluationRepository Evaluations { get; }

    public FakeTimeProvider Clock { get; } = new(Kickoff.AddDays(-1));

    public VerdyTeamSettings VerdySettings { get; } = new(VerdyExternalId);

    /// <summary>試合結果の取得元の設定（名前は、チームの取得元での ID と同じ「test-source」）。</summary>
    public MatchResultSourceSettings SourceSettings { get; } = new(VerdyExternalId.Source);

    /// <summary>取り込みのポートのフェイクを呼んだ順番（<see cref="FakeMatchResultSource"/> などの定数）。</summary>
    public List<string> Calls { get; } = [];

    public FakeMatchResultSource Source { get; }

    public FakeRawDataStore RawData { get; }

    public FakeFetchLog FetchLog { get; }

    public FakeSourceUsageReader Usage { get; } = new();

    public FakeProcessedMessageStore ProcessedMessages { get; }

    public FakeEventPublisher Publisher { get; }

    public FakeSnapshotStore Snapshots { get; } = new();

    /// <summary>予定の試合（ID 10）。指定しなければ、ヴェルディのホームの試合。</summary>
    public Match SeedScheduledMatch(TeamId? home = null, TeamId? away = null) =>
        Matches.Seed(Match.Schedule(Season.Create("2026-27").ShouldSucceed(), KickoffTime.From(Kickoff), home ?? Verdy, away ?? Opponent)
            .ShouldSucceed()
            .WithId(MatchId.Value));

    /// <summary>終わった試合（ID 10。スコアはホームから見た向き）。指定しなければ、ヴェルディのホームの試合。</summary>
    public Match SeedFinishedMatch(int homeGoals, int awayGoals, TeamId? home = null, TeamId? away = null)
    {
        var match = SeedScheduledMatch(home, away);
        match.RecordResult(Score.Create(homeGoals, awayGoals).ShouldSucceed()).ShouldSucceed();
        return match;
    }

    /// <summary>
    /// 試合を入れる（ID は指定する）。score を指定すると、終わった試合にする（ホームから見た向き）。
    /// シーズンを指定しなければ「2026-27」。
    /// </summary>
    public Match SeedMatch(int id, DateTimeOffset kickoff, TeamId home, TeamId away, (int Home, int Away)? score = null, string season = "2026-27")
    {
        var match = Match.Schedule(Season.Create(season).ShouldSucceed(), KickoffTime.From(kickoff), home, away).ShouldSucceed().WithId(id);
        if (score is { } s)
        {
            match.RecordResult(Score.Create(s.Home, s.Away).ShouldSucceed()).ShouldSucceed();
        }

        return Matches.Seed(match);
    }

    /// <summary>時計を、キックオフから指定した秒数だけずらした時刻にする（負ならキックオフより前）。</summary>
    public void SetClockToKickoff(int secondsFromKickoff) => Clock.SetUtcNow(Kickoff.AddSeconds(secondsFromKickoff));

    /// <summary>保存の回数と監査ログを数え直す（テストの準備で保存したあと、確かめたい処理の前に呼ぶ）。</summary>
    public Harness ResetSaveCount()
    {
        Database.ResetCounts();
        AuditLog.Entries.Clear();
        return this;
    }

    public SaveMyPrediction SaveMyPrediction() => new(Matches, Teams, Predictions, AuditLog, Database, VerdySettings, Clock);

    public DeleteMyPrediction DeleteMyPrediction() => new(Matches, Predictions, AuditLog, Database, Clock);

    public SaveMatchReview SaveMatchReview() =>
        new(Matches, Teams, Players, Tags, Reviews, AuditLog, Database, VerdySettings, Clock);

    public GetMatchReview GetMatchReview() => new(Matches, Teams, Players, Tags, Reviews, VerdySettings);

    public GetMasters GetMasters() => new(Players, Tags);

    public RegisterPlayer RegisterPlayer() => new(Players, Database);

    public ChangePlayer ChangePlayer() => new(Players, Database);

    public CreateTag CreateTag() => new(Tags, Database);

    public ChangeTag ChangeTag() => new(Tags, Database);

    public ListMatches ListMatches() => new(Matches, Teams, Predictions, Reviews, Players, VerdySettings, Clock);

    public GetDataStatus GetDataStatus() => new(FetchLog, Usage, Matches, Teams, SourceSettings, VerdySettings, Clock);

    public SuggestTags SuggestTags() => new(Suggester, Tags);

    public UpdateForecast UpdateForecast() => new(Matches, Teams, ModelVersions, Forecasts, Database, VerdySettings, Clock);

    public RecalculateRatings RecalculateRatings() => new(Matches, ModelVersions, TeamRatings, Database, Clock);

    public GetNextMatch GetNextMatch() => new(Matches, Teams, Predictions, VerdySettings, Clock);

    public GetMyPrediction GetMyPrediction() => new(Matches, Teams, Predictions, VerdySettings, Clock);

    public RevealModelForecast RevealModelForecast() =>
        new(Matches, Teams, Predictions, Forecasts, ModelVersions, UpdateForecast(), Database, VerdySettings, Clock);

    public EvaluateMatches EvaluateMatches() => new(Matches, Teams, Forecasts, Predictions, Evaluations, Database, VerdySettings);

    public GetEvaluationSummary GetEvaluationSummary() => new(Matches, Teams, Evaluations, VerdySettings);

    public ExportSnapshot ExportSnapshot() =>
        new(Matches, Teams, Forecasts, Predictions, Evaluations, Reviews, Players, Tags, Snapshots, VerdySettings, Clock);

    public ImportSeason ImportSeason() => new(Source, RawData, FetchLog, Matches, Teams, Database, SourceSettings, Clock);

    public SyncSeason SyncSeason() =>
        new(ImportSeason(), RecalculateRatings(), UpdateForecast(), EvaluateMatches(), Teams, Database, VerdySettings);

    public ProcessMatchEvent ProcessMatchEvent() =>
        new(
            ProcessedMessages,
            Publisher,
            Matches,
            Teams,
            FetchLog,
            ImportSeason(),
            RecalculateRatings(),
            UpdateForecast(),
            EvaluateMatches(),
            Database,
            SourceSettings,
            VerdySettings,
            Clock);
}
