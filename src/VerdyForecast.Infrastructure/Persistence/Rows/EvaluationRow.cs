using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>
/// 試合ごとの答え合わせの結果（Evaluations。Domain の MatchEvaluation を写したもの）。試合と対象の組が主キーで、答え合わせし直すたびに、
/// その試合の行をすべて置き換える。評価指標は丸めずに float（53ビット）で持ち、使った予想の日時は予想と同じ細かさで持つ。
/// </summary>
internal sealed class EvaluationRow
{
    public required MatchId MatchId { get; init; }

    /// <summary>何の予想か（DB には名前で保存する）。</summary>
    public required EvaluationSubject Subject { get; init; }

    public required double Rps { get; init; }

    public required double Brier { get; init; }

    public required double LogLoss { get; init; }

    public required bool Hit { get; init; }

    /// <summary>予想スコアが当たったか（ベースラインは予想スコアがないので null。GoalDifference と一緒に、そろうか両方 null）。</summary>
    public bool? ExactScore { get; init; }

    /// <summary>予想スコアの得失点差が当たったか（ExactScore と一緒に、そろうか両方 null）。</summary>
    public bool? GoalDifference { get; init; }

    /// <summary>使ったモデルの予想のバージョン（モデルの行だけ。ほかの行は、下の2つと一緒に null）。</summary>
    public Name? ModelVersionName { get; init; }

    /// <summary>使ったモデルの予想を作った日時（UTC）。</summary>
    public DateTimeOffset? ForecastCreatedAt { get; init; }

    /// <summary>使ったモデルの予想の、材料に使ったデータの時点（UTC）。</summary>
    public DateTimeOffset? ForecastDataAsOf { get; init; }
}
