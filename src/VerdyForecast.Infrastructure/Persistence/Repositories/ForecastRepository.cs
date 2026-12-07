using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Forecasting;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// モデルの予想の保存と取得（3-1 のポートの約束）。予想は足すだけ。一覧は、同じユースケースで足した保存前の予想も返す。
/// 読み戻しは Domain の <see cref="Forecast.Restore"/> と <see cref="ScoreDistribution.Restore"/> を通す（勝ち・分け・負けの確率の列は使わず、
/// 分布から計算し直す）。決まりに合わない行があれば例外になる。
/// </summary>
internal sealed class ForecastRepository(VerdyForecastDbContext db) : IForecastRepository
{
    // 指定の試合の分を DB から読み込んでから、変更の追跡の中（足したものを含む）から返す。並びは作った日時の順で、同じ日時なら ID の順
    // （ID は HiLo で足したときに決まり、同じプロセスの中では足した順に大きくなる）
    public async Task<IReadOnlyList<Forecast>> ListByMatchAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        await db.Forecasts.Where(r => r.MatchId == matchId).LoadAsync(cancellationToken);
        return
        [
            .. db.Forecasts.Local
                .Where(r => r.MatchId == matchId)
                .OrderBy(r => r.CreatedAt)
                .ThenBy(r => r.Id)
                .Select(ToDomain),
        ];
    }

    public async Task AddAsync(Forecast forecast, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(forecast);
        await db.Forecasts.AddAsync(ToRow(forecast), cancellationToken);
    }

    private static ForecastRow ToRow(Forecast forecast) => new()
    {
        MatchId = forecast.MatchId,
        ModelVersionName = forecast.ModelVersionName,
        CreatedAt = forecast.CreatedAt,
        DataAsOf = forecast.DataAsOf,
        HomeRatingBefore = forecast.HomeRatingBefore,
        AwayRatingBefore = forecast.AwayRatingBefore,
        HomeExpectedGoals = forecast.ExpectedGoals.Home,
        AwayExpectedGoals = forecast.ExpectedGoals.Away,
        HomeWinProbability = forecast.Outcomes.HomeWin,
        DrawProbability = forecast.Outcomes.Draw,
        AwayWinProbability = forecast.Outcomes.AwayWin,
        ScoreDistribution = [.. forecast.Distribution.All.Select(s => s.Probability)],
        EloStartSeason = forecast.EloStartSeason,
    };

    private static Forecast ToDomain(ForecastRow row) =>
        Forecast.Restore(
            row.MatchId,
            row.ModelVersionName,
            row.CreatedAt,
            row.DataAsOf,
            row.HomeRatingBefore,
            row.AwayRatingBefore,
            ExpectedGoals.Create(row.HomeExpectedGoals, row.AwayExpectedGoals).Value,
            ScoreDistribution.Restore(row.ScoreDistribution).Value,
            row.EloStartSeason).Value;
}
