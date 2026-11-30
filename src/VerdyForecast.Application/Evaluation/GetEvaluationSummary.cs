using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;

namespace VerdyForecast.Application.Evaluation;

/// <summary>
/// 画面 S4（答え合わせ）の成績のまとめを出す（作業指示書 3-2b-3）。読むだけで、何も書き込まない。
/// 読むのは、保存した答え合わせの結果（終わった試合のもの）と試合とチームだけで、モデルの予想は読まない
/// （脅威モデルの T11。依存ルールのテストの ScreenReadTests で確かめる）。
/// まとめ方は Domain の <see cref="EvaluationReport"/>（比べる相手がそろった試合だけで比べ、シーズンごとに試合の数も出す）。
/// 終わったヴェルディの試合がないとき（まだ何も取り込んでいないときも）は、失敗にせず null を返す。
/// 試合があるのにヴェルディのチームが見つからないのは、設定の誤りなので失敗にする（画面 S1 と同じ）。
/// </summary>
public sealed class GetEvaluationSummary(
    IMatchRepository matches,
    ITeamRepository teams,
    IEvaluationRepository evaluations,
    VerdyTeamSettings verdyTeam)
{
    public async Task<Result<EvaluationReport?>> ExecuteAsync(CancellationToken cancellationToken)
    {
        var schedule = await matches.ListAsync(cancellationToken);
        if (schedule.Count == 0)
        {
            return Result.Success<EvaluationReport?>(null);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<EvaluationReport?>(ApplicationErrors.VerdyNotRegistered);
        }

        var report = EvaluationReport.Build(schedule, verdyTeamId.Value, await evaluations.ListAsync(cancellationToken));
        return Result.Success<EvaluationReport?>(report.Seasons.Count == 0 ? null : report);
    }
}
