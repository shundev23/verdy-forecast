using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Tests.Fakes;

// モデルの予想、モデルのバージョン、レーティングの記録のフェイク

internal sealed class FakeForecastRepository(FakeDatabase database) : IForecastRepository
{
    public List<Forecast> Items { get; } = [];

    /// <summary>試合ごとの一覧を頼まれた試合（頼まれた順）。</summary>
    public List<MatchId> ListByMatchRequests { get; } = [];

    // 作った日時の順。同じ日時なら足した順（OrderBy は並びを保つので、足した順になる）
    public Task<IReadOnlyList<Forecast>> ListByMatchAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        ListByMatchRequests.Add(matchId);
        return Task.FromResult<IReadOnlyList<Forecast>>([.. Items.Where(f => f.MatchId == matchId).OrderBy(f => f.CreatedAt)]);
    }

    public Task AddAsync(Forecast forecast, CancellationToken cancellationToken)
    {
        Items.Add(forecast);
        database.RecordChange();
        return Task.CompletedTask;
    }
}

internal sealed class FakeModelVersionRepository : IModelVersionRepository
{
    public List<ModelVersion> Items { get; } = [];

    public Task<IReadOnlyList<ModelVersion>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ModelVersion>>([.. Items]);
}

internal sealed class FakeEvaluationRepository(FakeDatabase database) : IEvaluationRepository
{
    public List<MatchEvaluation> Items { get; } = [];

    /// <summary>置き換えた回数（試合ごとに数える）。</summary>
    public int ReplaceCount { get; private set; }

    /// <summary>一覧を、入れた順と逆の順で返す（並びの順によらずに比べていることを確かめるため）。</summary>
    public bool ListInReverseOrder { get; set; }

    public Task<IReadOnlyList<MatchEvaluation>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MatchEvaluation>>(ListInReverseOrder ? [.. Enumerable.Reverse(Items)] : [.. Items]);

    public Task ReplaceForMatchAsync(MatchId matchId, IReadOnlyList<MatchEvaluation> evaluations, CancellationToken cancellationToken)
    {
        if (evaluations.Any(e => e.MatchId != matchId))
        {
            throw new ArgumentException("ほかの試合の結果が入っています。", nameof(evaluations));
        }

        Items.RemoveAll(e => e.MatchId == matchId);
        Items.AddRange(evaluations);
        ReplaceCount++;
        database.RecordChange();
        return Task.CompletedTask;
    }
}

internal sealed class FakeTeamRatingRepository(FakeDatabase database) : ITeamRatingRepository
{
    public Dictionary<Name, List<RatingChange>> Items { get; } = [];

    /// <summary>置き換えた回数（バージョンごとに数える）。</summary>
    public int ReplaceCount { get; private set; }

    public Task<IReadOnlyList<RatingChange>> ListAsync(Name modelVersionName, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RatingChange>>(Items.TryGetValue(modelVersionName, out var changes) ? [.. changes] : []);

    public Task ReplaceAllAsync(Name modelVersionName, IReadOnlyList<RatingChange> changes, CancellationToken cancellationToken)
    {
        Items[modelVersionName] = [.. changes];
        ReplaceCount++;
        database.RecordChange();
        return Task.CompletedTask;
    }
}
