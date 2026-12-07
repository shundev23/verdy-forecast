using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// モデルのバージョンの取得（3-1 のポートの約束）。アプリは書かない表なので、変更の追跡に入れずに読む（一覧を変更の追跡から返す決まりの例外。
/// 作業指示書の「4-1c で決めたこと」）。読み戻しは Domain の作り方を通し、決まりに合わない行（手で入れた範囲の外の値など）があれば例外になる。
/// </summary>
internal sealed class ModelVersionRepository(VerdyForecastDbContext db) : IModelVersionRepository
{
    // ポートは並びの順を決めていない。毎回同じ順にするため、名前の序数の順に並べる
    public async Task<IReadOnlyList<ModelVersion>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await db.ModelVersions.AsNoTracking().ToListAsync(cancellationToken);
        return [.. rows.OrderBy(r => r.Name.Value, StringComparer.Ordinal).Select(ToDomain)];
    }

    private static ModelVersion ToDomain(ModelVersionRow row) =>
        ModelVersion.Create(
            row.Name,
            EloSettings.Create(row.EloK, row.EloHomeAdvantage, row.EloCarryOver).Value,
            GoalModelCoefficients.Create(row.HomeIntercept, row.AwayIntercept, row.Slope).Value,
            KickoffTime.From(row.CoefficientsDataCutoff),
            row.BeatsBaselines);
}
