using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Reviews;

/// <summary>
/// 1チームの、1試合のスタッツ（公式サイトを見て手で入れる数字。作業指示書 3-2。項目は仮で、使いながら見直す）。
/// 入れていない項目は null。上限は入力の検証（作業指示書 3-3）で確かめる。
/// </summary>
public sealed record TeamMatchStats
{
    public const int MaxPossessionPercent = 100;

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
        // null の項目は、比べると false になるので、入れた項目だけを確かめる
        if (possessionPercent is < 0 or > MaxPossessionPercent)
        {
            return Result.Failure<TeamMatchStats>(ReviewErrors.PossessionOutOfRange);
        }

        if (shots < 0 || shotsOnTarget < 0 || cornerKicks < 0 || distanceKm < 0m || sprints < 0)
        {
            return Result.Failure<TeamMatchStats>(ReviewErrors.NegativeStatsValue);
        }

        if (shotsOnTarget > shots)
        {
            return Result.Failure<TeamMatchStats>(ReviewErrors.ShotsOnTargetExceedShots);
        }

        return Result.Success(new TeamMatchStats(possessionPercent, shots, shotsOnTarget, cornerKicks, distanceKm, sprints));
    }
}
