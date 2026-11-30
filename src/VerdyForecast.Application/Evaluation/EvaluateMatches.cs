using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Evaluation;

/// <summary>答え合わせをしなかった理由（ログに出す）。</summary>
public enum EvaluationSkipReason
{
    /// <summary>試合がまだ1つもない（何も取り込んでいない）</summary>
    NoMatches,

    /// <summary>終わったヴェルディの試合も、保存した答え合わせの結果もない</summary>
    NothingToEvaluate,
}

/// <summary>答え合わせし直した結果。</summary>
/// <param name="Outcome">何をしたか。</param>
/// <param name="ReplacedMatches">結果を置き換えた試合（試合の ID の順）。</param>
/// <param name="SkipReason">Skipped のときの理由。ほかは null。</param>
public sealed record EvaluationUpdate(StageOutcome Outcome, IReadOnlyList<MatchId> ReplacedMatches, EvaluationSkipReason? SkipReason);

/// <summary>
/// 終わったヴェルディの試合の答え合わせをする（作業指示書 3-2b-3）。試合後の処理（3-2c）が、RatingsRecalculated のメッセージで呼ぶ。
/// 入力を取らず、毎回、終わったヴェルディの試合をすべて答え合わせし直して、結果が変わった試合だけ置き換える
/// （過去のシーズンを取り込むとリーグ平均の頻度が変わり、シーズンの取り込みで、ほかの試合のスコアが訂正されることがあるため）。
/// どの行を作るかは Domain の <see cref="VerdyMatchEvaluation"/> が決める。保存した結果とは、試合と対象の組で比べる（並びの順によらない）。
/// 答え合わせの対象から外れた試合（ヴェルディのチームを取り込み直したときなど）の結果は消す。
/// 試合がまだ1つもないときと、対象も保存した結果もないときは、することがない。試合があるのにヴェルディのチームが見つからないのは、
/// 設定の誤りなので失敗にする（予想を作り直す段階と同じ）。監査ログには残さない（自分の記録ではなく、データから計算し直したものなので）。
/// </summary>
public sealed class EvaluateMatches(
    IMatchRepository matches,
    ITeamRepository teams,
    IForecastRepository forecasts,
    IMyPredictionRepository predictions,
    IEvaluationRepository evaluations,
    IUnitOfWork unitOfWork,
    VerdyTeamSettings verdyTeam)
{
    /// <summary>答え合わせし直して、置き換えたときだけ保存する。</summary>
    public async Task<Result<EvaluationUpdate>> ExecuteAsync(CancellationToken cancellationToken)
    {
        var staged = await StageAsync(cancellationToken);
        if (staged.IsSuccess && staged.Value.Outcome == StageOutcome.Changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return staged;
    }

    /// <summary>答え合わせし直して置き換えるが、保存はしない（3-2c で、処理済みの記録と1回で保存するため）。</summary>
    public async Task<Result<EvaluationUpdate>> StageAsync(CancellationToken cancellationToken)
    {
        var schedule = await matches.ListAsync(cancellationToken);
        if (schedule.Count == 0)
        {
            return Skipped(EvaluationSkipReason.NoMatches);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<EvaluationUpdate>(ApplicationErrors.VerdyNotRegistered);
        }

        var targets = VerdyMatchEvaluation.TargetsOf(schedule, verdyTeamId.Value);
        var stored = (await evaluations.ListAsync(cancellationToken))
            .GroupBy(e => e.MatchId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<MatchEvaluation>)[.. g]);
        if (targets.Count == 0 && stored.Count == 0)
        {
            return Skipped(EvaluationSkipReason.NothingToEvaluate);
        }

        // 全部の試合を答え合わせしてから置き換える
        var replacements = new SortedDictionary<int, (MatchId Id, IReadOnlyList<MatchEvaluation> Rows)>();
        foreach (var match in targets)
        {
            var rows = VerdyMatchEvaluation.Evaluate(
                match,
                schedule,
                verdyTeamId.Value,
                await forecasts.ListByMatchAsync(match.Id, cancellationToken),
                await predictions.FindByMatchAsync(match.Id, cancellationToken));
            if (!IsSame(stored.GetValueOrDefault(match.Id, []), rows))
            {
                replacements[match.Id.Value] = (match.Id, rows);
            }
        }

        // 答え合わせの対象から外れた試合の結果は消す
        var targetIds = targets.Select(m => m.Id).ToHashSet();
        foreach (var matchId in stored.Keys.Where(id => !targetIds.Contains(id)))
        {
            replacements[matchId.Value] = (matchId, []);
        }

        foreach (var (id, rows) in replacements.Values)
        {
            await evaluations.ReplaceForMatchAsync(id, rows, cancellationToken);
        }

        var replaced = replacements.Values.Select(r => r.Id).ToList();
        return Result.Success(new EvaluationUpdate(
            replaced.Count == 0 ? StageOutcome.Unchanged : StageOutcome.Changed,
            replaced,
            SkipReason: null));
    }

    // 試合と対象の組で比べる（並びの順によらない。record なので値で比べる）
    private static bool IsSame(IReadOnlyList<MatchEvaluation> stored, IReadOnlyList<MatchEvaluation> computed) =>
        stored.Count == computed.Count
        && stored.OrderBy(e => e.Subject).SequenceEqual(computed.OrderBy(e => e.Subject));

    private static Result<EvaluationUpdate> Skipped(EvaluationSkipReason reason) =>
        Result.Success(new EvaluationUpdate(StageOutcome.Skipped, [], reason));
}
