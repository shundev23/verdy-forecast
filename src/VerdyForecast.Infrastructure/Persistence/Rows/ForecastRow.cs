using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>
/// モデルの予想（Forecasts。Domain の Forecast を写したもの）。足すだけで、変えない。double の値は丸めずに float（53ビット）で持つ。
/// スコアの分布は、確率の121個の JSON の配列（作業指示書の「4-1c で決めたこと」の②）。勝ち・分け・負けの確率の3列は、手で流す SQL のために書き、
/// 読み戻しには使わない（分布から計算し直す）。
/// </summary>
internal sealed class ForecastRow
{
    /// <summary>足した順の番号（HiLo で、足したときに決まる。作った日時が同じ予想の、並びの順を決める）。</summary>
    public int Id { get; init; }

    public required MatchId MatchId { get; init; }

    public required Name ModelVersionName { get; init; }

    /// <summary>予想を作った日時（UTC）。</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>材料に使ったデータの時点（UTC）。</summary>
    public required DateTimeOffset DataAsOf { get; init; }

    public required double HomeRatingBefore { get; init; }

    public required double AwayRatingBefore { get; init; }

    public required double HomeExpectedGoals { get; init; }

    public required double AwayExpectedGoals { get; init; }

    /// <summary>ホームの勝ちの確率（分布を足し合わせたもの。読み戻しには使わない）。</summary>
    public required double HomeWinProbability { get; init; }

    /// <summary>引き分けの確率（分布を足し合わせたもの。読み戻しには使わない）。</summary>
    public required double DrawProbability { get; init; }

    /// <summary>アウェイの勝ちの確率（分布を足し合わせたもの。読み戻しには使わない）。</summary>
    public required double AwayWinProbability { get; init; }

    /// <summary>スコアの分布（[ホームの得点 × 11 + アウェイの得点] の確率の121個。Domain の ScoreDistribution.All の順）。</summary>
    public required double[] ScoreDistribution { get; init; }

    /// <summary>Elo の計算を始めたシーズン（評価手順書 9.4 で、試合のシーズンと比べる）。</summary>
    public required Season EloStartSeason { get; init; }
}
