using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Tests.Fakes;

// モデルの予想、モデルのバージョン、レーティングの記録のフェイク

internal sealed class FakeForecastRepository(FakeDatabase database) : IForecastRepository
{
    public List<Forecast> Items { get; } = [];

    // 作った日時の順。同じ日時なら足した順（OrderBy は並びを保つので、足した順になる）
    public Task<IReadOnlyList<Forecast>> ListByMatchAsync(MatchId matchId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Forecast>>([.. Items.Where(f => f.MatchId == matchId).OrderBy(f => f.CreatedAt)]);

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
