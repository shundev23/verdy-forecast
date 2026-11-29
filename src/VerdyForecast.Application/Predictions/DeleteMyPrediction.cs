using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Application.Predictions;

/// <summary>
/// 自分の予想を消す（作業指示書 3-2）。キックオフ以降、延期中、終了後と、モデルの予想を見たあとは消せない
/// （判定は Domain の <see cref="MyPrediction.CheckCanDelete"/>）。消した項目を監査ログに残して、まとめて1回で保存する。
/// </summary>
public sealed class DeleteMyPrediction(
    IMatchRepository matches,
    IMyPredictionRepository predictions,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
{
    public async Task<Result> ExecuteAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        var match = await matches.FindAsync(matchId, cancellationToken);
        if (match is null)
        {
            return Result.Failure(ApplicationErrors.MatchNotFound);
        }

        var prediction = await predictions.FindByMatchAsync(match.Id, cancellationToken);
        if (prediction is null)
        {
            return Result.Failure(ApplicationErrors.PredictionNotFound);
        }

        // 監査ログの日時は、消してよいかを確かめる前に読む。確かめるときの時刻より前なので、
        // 受け付けた削除は、必ずキックオフより前の日時で残る
        var deletedAt = clock.GetUtcNow();
        var canDelete = prediction.CheckCanDelete(match, clock);
        if (canDelete.IsFailure)
        {
            return canDelete;
        }

        await predictions.RemoveAsync(prediction, cancellationToken);
        await auditLog.AddAsync(
            MyPredictionAudit.Entry(prediction, AuditAction.Deleted, deletedAt, MyPredictionAudit.ItemsOf(prediction)),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
