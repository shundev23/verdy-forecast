using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Application.Ratings;

/// <summary>レーティングを計算し直さなかった理由（ログに出す）。</summary>
public enum RatingsSkipReason
{
    /// <summary>モデルのバージョンが1つもない（4-7 で、まだ登録していない）</summary>
    NoModelVersions,

    /// <summary>試合が1つもない（まだ取り込んでいない）</summary>
    NoMatches,
}

/// <summary>レーティングを計算し直した結果。</summary>
/// <param name="Outcome">何をしたか。</param>
/// <param name="ReplacedVersions">記録を置き換えたモデルのバージョン（名前の順）。</param>
/// <param name="SkipReason">Skipped のときの理由。ほかは null。</param>
public sealed record RatingsRecalculation(StageOutcome Outcome, IReadOnlyList<Name> ReplacedVersions, RatingsSkipReason? SkipReason);

/// <summary>
/// 登録されているモデルのバージョンごとに、Elo レーティングを最初から計算し直して、試合ごとの変化の記録（TeamRatings）を置き換える（作業指示書 3-2）。
/// 計算の手順は、モデルの予想と同じ（Domain の <see cref="EloReplay"/>）。反映するのは、終わっていて、キックオフが今以前の試合。
/// どのバージョンも先に計算してから置き換えるので、日程の誤りなどで計算に失敗したときは、何も置き換えない。
/// 記録が今と同じバージョンは、置き換えない（同じメッセージが何度届いても、書き込みが増えないように）。
/// </summary>
public sealed class RecalculateRatings(
    IMatchRepository matches,
    IModelVersionRepository modelVersions,
    ITeamRatingRepository teamRatings,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
{
    /// <summary>計算し直して、置き換えたときだけ保存する。</summary>
    public async Task<Result<RatingsRecalculation>> ExecuteAsync(CancellationToken cancellationToken)
    {
        var staged = await StageAsync(cancellationToken);
        if (staged.IsSuccess && staged.Value.Outcome == StageOutcome.Changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return staged;
    }

    /// <summary>計算し直して置き換えるが、保存はしない（3-2c で、ほかの段階や処理済みの記録と1回で保存するため）。</summary>
    public async Task<Result<RatingsRecalculation>> StageAsync(CancellationToken cancellationToken)
    {
        var versions = await modelVersions.ListAsync(cancellationToken);
        if (versions.Count == 0)
        {
            return Skipped(RatingsSkipReason.NoModelVersions);
        }

        var schedule = await matches.ListAsync(cancellationToken);
        var seasons = EloReplay.SeasonsOf(schedule);
        if (seasons.Count == 0)
        {
            return Skipped(RatingsSkipReason.NoMatches);
        }

        // 日程にある最後のシーズンまでを計算する（まだ試合のないシーズンは、始めるだけで、記録は増えない）
        var now = clock.GetUtcNow();
        var lastSeason = seasons[^1].Season;
        var replays = new List<(Name Version, IReadOnlyList<RatingChange> Changes)>();
        foreach (var version in versions.OrderBy(v => v.Name.Value, StringComparer.Ordinal))
        {
            var replay = EloReplay.Run(schedule, version.Elo, lastSeason, now);
            if (replay.IsFailure)
            {
                return Result.Failure<RatingsRecalculation>(replay.Error);
            }

            replays.Add((version.Name, replay.Value.Changes));
        }

        var replaced = new List<Name>();
        foreach (var (name, changes) in replays)
        {
            // record なので、値で比べる（Elo の値は double のまま保存するので、同じ計算なら同じ値になる）
            var stored = await teamRatings.ListAsync(name, cancellationToken);
            if (stored.SequenceEqual(changes))
            {
                continue;
            }

            await teamRatings.ReplaceAllAsync(name, changes, cancellationToken);
            replaced.Add(name);
        }

        var outcome = replaced.Count == 0 ? StageOutcome.Unchanged : StageOutcome.Changed;
        return Result.Success(new RatingsRecalculation(outcome, replaced, SkipReason: null));
    }

    private static Result<RatingsRecalculation> Skipped(RatingsSkipReason reason) =>
        Result.Success(new RatingsRecalculation(StageOutcome.Skipped, [], reason));
}
