using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Tests.Fakes;

// リポジトリのフェイク。テストの準備で入れるもの（Seed）は、保存済みとして扱い、変更の数に入れない

internal sealed class FakeMatchRepository(FakeDatabase database) : IMatchRepository
{
    private readonly Dictionary<ExternalId, MatchId> _externalIds = [];

    public List<Match> Items { get; } = [];

    /// <summary>試合を読んだ回数（何かを読む前に断ることを確かめるため。3-3）。</summary>
    public int ReadCalls { get; private set; }

    public Match Seed(Match match)
    {
        Items.Add(match);
        return match;
    }

    /// <summary>取り込み済みの試合として入れる（取得元での ID と一緒に）。</summary>
    public Match Seed(Match match, ExternalId externalId)
    {
        Items.Add(match);
        _externalIds.Add(externalId, match.Id);
        return match;
    }

    public Task<Match?> FindAsync(MatchId id, CancellationToken cancellationToken)
    {
        ReadCalls++;
        return Task.FromResult(Items.SingleOrDefault(m => m.Id == id));
    }

    public Task<Match?> FindByExternalIdAsync(ExternalId externalId, CancellationToken cancellationToken)
    {
        ReadCalls++;
        return Task.FromResult(FindByExternalId(externalId));
    }

    /// <summary>取得元での ID で探す（テストで確かめるときに使う、待たずに返す版）。</summary>
    public Match? FindByExternalId(ExternalId externalId) =>
        _externalIds.TryGetValue(externalId, out var id) ? Items.SingleOrDefault(m => m.Id == id) : null;

    public Task<IReadOnlyList<Match>> ListAsync(CancellationToken cancellationToken)
    {
        ReadCalls++;
        return Task.FromResult<IReadOnlyList<Match>>([.. Items]);
    }

    public Task AddAsync(Match match, ExternalId externalId, CancellationToken cancellationToken)
    {
        match.WithId(Items.Count == 0 ? 1 : Items.Max(m => m.Id.Value) + 1);
        Items.Add(match);
        _externalIds.Add(externalId, match.Id);
        database.RecordChange();
        return Task.CompletedTask;
    }

    public Task AddExternalIdAsync(MatchId id, ExternalId externalId, CancellationToken cancellationToken)
    {
        _externalIds.Add(externalId, id);
        database.RecordChange();
        return Task.CompletedTask;
    }
}

internal sealed class FakeTeamRepository(FakeDatabase database) : ITeamRepository
{
    private readonly Dictionary<ExternalId, TeamId> _externalIds = [];

    public List<Team> Items { get; } = [];

    public Team Seed(Team team, ExternalId externalId)
    {
        Items.Add(team);
        _externalIds.Add(externalId, team.Id);
        return team;
    }

    public Task<Team?> FindAsync(TeamId id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.SingleOrDefault(t => t.Id == id));

    public Task<Team?> FindByExternalIdAsync(ExternalId externalId, CancellationToken cancellationToken) =>
        Task.FromResult(_externalIds.TryGetValue(externalId, out var id) ? Items.SingleOrDefault(t => t.Id == id) : null);

    public Task<IReadOnlyList<Team>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Team>>([.. Items]);

    public Task AddAsync(Team team, ExternalId externalId, CancellationToken cancellationToken)
    {
        team.WithId(Items.Count == 0 ? 1 : Items.Max(t => t.Id.Value) + 1);
        Items.Add(team);
        _externalIds.Add(externalId, team.Id);
        database.RecordChange();
        return Task.CompletedTask;
    }

    public Task AddExternalIdAsync(TeamId id, ExternalId externalId, CancellationToken cancellationToken)
    {
        _externalIds.Add(externalId, id);
        database.RecordChange();
        return Task.CompletedTask;
    }
}

internal sealed class FakePlayerRepository(FakeDatabase database) : IPlayerRepository
{
    /// <summary>名簿（テストの準備で直接入れたものは、保存済みとして扱う）。</summary>
    public List<Player> Items { get; } = [];

    public Task<IReadOnlyList<Player>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Player>>([.. Items]);

    public Task<Player?> FindAsync(PlayerId id, CancellationToken cancellationToken) => Task.FromResult(Items.SingleOrDefault(p => p.Id == id));

    public Task AddAsync(Player player, CancellationToken cancellationToken)
    {
        player.WithId(Items.Count == 0 ? 1 : Items.Max(p => p.Id.Value) + 1);
        Items.Add(player);
        database.RecordChange();
        return Task.CompletedTask;
    }
}

internal sealed class FakeTagRepository(FakeDatabase database) : ITagRepository
{
    /// <summary>タグのマスタ（テストの準備で直接入れたものは、保存済みとして扱う）。</summary>
    public List<Tag> Items { get; } = [];

    /// <summary>タグを読んだ回数（何かを読む前に断ることを確かめるため。3-3）。</summary>
    public int ReadCalls { get; private set; }

    public Task<IReadOnlyList<Tag>> ListAsync(CancellationToken cancellationToken)
    {
        ReadCalls++;
        return Task.FromResult<IReadOnlyList<Tag>>([.. Items]);
    }

    public Task<Tag?> FindAsync(TagId id, CancellationToken cancellationToken)
    {
        ReadCalls++;
        return Task.FromResult(Items.SingleOrDefault(t => t.Id == id));
    }

    public Task AddAsync(Tag tag, CancellationToken cancellationToken)
    {
        tag.WithId(Items.Count == 0 ? 1 : Items.Max(t => t.Id.Value) + 1);
        Items.Add(tag);
        database.RecordChange();
        return Task.CompletedTask;
    }
}

internal sealed class FakeMyPredictionRepository(FakeDatabase database) : IMyPredictionRepository
{
    public List<MyPrediction> Items { get; } = [];

    /// <summary>1試合ずつ読んだ回数（まとめて読むはずの取得が、試合ごとに読んでいないかを確かめるため）。</summary>
    public int FindByMatchCalls { get; private set; }

    public Task<MyPrediction?> FindByMatchAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        FindByMatchCalls++;
        return Task.FromResult(Items.SingleOrDefault(p => p.MatchId == matchId));
    }

    /// <summary>まとめて読んだときに頼まれた試合（呼ばれた順。1回で読んだか、どの試合を頼んだかを確かめるため）。</summary>
    public List<IReadOnlyCollection<MatchId>> ListByMatchesRequests { get; } = [];

    // 並びの順は決めない約束なので、足した順の逆で返す（使う側が順番に頼っていないことを確かめるため）
    public Task<IReadOnlyList<MyPrediction>> ListByMatchesAsync(IReadOnlyCollection<MatchId> matchIds, CancellationToken cancellationToken)
    {
        ListByMatchesRequests.Add([.. matchIds]);
        return Task.FromResult<IReadOnlyList<MyPrediction>>([.. Items.Where(p => matchIds.Contains(p.MatchId)).Reverse()]);
    }

    public Task AddAsync(MyPrediction prediction, CancellationToken cancellationToken)
    {
        // 1試合に1つ（本番では DB の一意の制約）
        Items.ShouldNotContain(p => p.MatchId == prediction.MatchId);
        Items.Add(prediction);
        database.RecordChange();
        return Task.CompletedTask;
    }

    public Task RemoveAsync(MyPrediction prediction, CancellationToken cancellationToken)
    {
        Items.Remove(prediction).ShouldBeTrue();
        database.RecordChange();
        return Task.CompletedTask;
    }
}

internal sealed class FakeMatchReviewRepository(FakeDatabase database) : IMatchReviewRepository
{
    public List<MatchReview> Items { get; } = [];

    /// <summary>1試合ずつ読んだ回数（まとめて読むはずの取得が、試合ごとに読んでいないかを確かめるため）。</summary>
    public int FindByMatchCalls { get; private set; }

    public Task<MatchReview?> FindByMatchAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        FindByMatchCalls++;
        return Task.FromResult(Items.SingleOrDefault(r => r.MatchId == matchId));
    }

    /// <summary>まとめて読んだときに頼まれた試合（呼ばれた順。1回で読んだか、どの試合を頼んだかを確かめるため）。</summary>
    public List<IReadOnlyCollection<MatchId>> ListByMatchesRequests { get; } = [];

    // 並びの順は決めない約束なので、足した順の逆で返す（使う側が順番に頼っていないことを確かめるため）
    public Task<IReadOnlyList<MatchReview>> ListByMatchesAsync(IReadOnlyCollection<MatchId> matchIds, CancellationToken cancellationToken)
    {
        ListByMatchesRequests.Add([.. matchIds]);
        return Task.FromResult<IReadOnlyList<MatchReview>>([.. Items.Where(r => matchIds.Contains(r.MatchId)).Reverse()]);
    }

    public Task AddAsync(MatchReview review, CancellationToken cancellationToken)
    {
        // 1試合に1つ（本番では DB の一意の制約）
        Items.ShouldNotContain(r => r.MatchId == review.MatchId);
        Items.Add(review);
        database.RecordChange();
        return Task.CompletedTask;
    }
}

internal sealed class FakeAuditLog(FakeDatabase database) : IAuditLog
{
    public List<AuditEntry> Entries { get; } = [];

    public Task AddAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        Entries.Add(entry);
        database.RecordChange();
        return Task.CompletedTask;
    }
}
