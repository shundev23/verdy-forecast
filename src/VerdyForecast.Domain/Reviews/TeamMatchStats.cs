using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Reviews;

/// <summary>
/// 1チームの、1試合のスタッツ（公式サイトを見て手で入れる数字。作業指示書 3-2。項目は仮で、使いながら見直す）。
/// 入れていない項目は null。上限は、入れ間違いを止めるための値（作業指示書 3-3）。
/// </summary>
public sealed record TeamMatchStats
{
    public const int MaxPossessionPercent = 100;

    /// <summary>シュート、枠内シュート、コーナーキックの上限。</summary>
    public const int MaxShotsOrCorners = 99;

    public const int MaxSprints = 999;

    public const decimal MaxDistanceKm = 200m;

    /// <summary>走行距離の刻み（小数第3位まで。DB の decimal の列で丸められて、保存し直したときに「変わった」にならないように）。</summary>
    public const decimal DistanceStepKm = 0.001m;

    private TeamMatchStats(int? possessionPercent, int? shots, int? shotsOnTarget, int? cornerKicks, decimal? distanceKm, int? sprints)
    {
        PossessionPercent = possessionPercent;
        Shots = shots;
        ShotsOnTarget = shotsOnTarget;
        CornerKicks = cornerKicks;
        DistanceKm = distanceKm;
        Sprints = sprints;
    }

    /// <summary>どの項目も入れていないスタッツ。</summary>
    public static TeamMatchStats Empty { get; } = new(null, null, null, null, null, null);

    /// <summary>ボール支配率（%、0〜100）。</summary>
    public int? PossessionPercent { get; }

    /// <summary>シュートの数。</summary>
    public int? Shots { get; }

    /// <summary>枠内シュートの数（シュートの数以下）。</summary>
    public int? ShotsOnTarget { get; }

    /// <summary>コーナーキックの数。</summary>
    public int? CornerKicks { get; }

    /// <summary>チームの走行距離（km）。</summary>
    public decimal? DistanceKm { get; }

    /// <summary>スプリントの回数。</summary>
    public int? Sprints { get; }

    public static Result<TeamMatchStats> Create(
        int? possessionPercent,
        int? shots,
        int? shotsOnTarget,
        int? cornerKicks,
        decimal? distanceKm,
        int? sprints)
    {
        // null の項目は、範囲の比べ方に当てはまらないので、入れた項目だけを確かめる
        if (possessionPercent is < 0 or > MaxPossessionPercent)
        {
            return Result.Failure<TeamMatchStats>(ReviewErrors.PossessionOutOfRange);
        }

        if (shots is < 0 or > MaxShotsOrCorners
            || shotsOnTarget is < 0 or > MaxShotsOrCorners
            || cornerKicks is < 0 or > MaxShotsOrCorners
            || sprints is < 0 or > MaxSprints
            || distanceKm is < 0m or > MaxDistanceKm)
        {
            return Result.Failure<TeamMatchStats>(ReviewErrors.StatsValueOutOfRange);
        }

        // 刻みは値で確かめる（115.2000 のように、小数の桁数だけが多い値も通す）
        if (distanceKm is { } distance && distance % DistanceStepKm != 0m)
        {
            return Result.Failure<TeamMatchStats>(ReviewErrors.DistanceInvalidStep);
        }

        if (shotsOnTarget > shots)
        {
            return Result.Failure<TeamMatchStats>(ReviewErrors.ShotsOnTargetExceedShots);
        }

        return Result.Success(new TeamMatchStats(possessionPercent, shots, shotsOnTarget, cornerKicks, distanceKm, sprints));
    }
}
