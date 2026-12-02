using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Predictions;

namespace VerdyForecast.Application.Predictions;

/// <summary>自分の予想の入力（ヴェルディから見た向き。画面 S2）。％は任意で、入れるときは3つとも入れる。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Choice">3択（勝ち・分け・負け）。</param>
/// <param name="VerdyGoals">予想スコアの、ヴェルディの得点。</param>
/// <param name="OpponentGoals">予想スコアの、相手の得点。</param>
/// <param name="WinPercentage">勝ちの％。</param>
/// <param name="DrawPercentage">引き分けの％。</param>
/// <param name="LossPercentage">負けの％。</param>
public sealed record SaveMyPredictionCommand(
    MatchId MatchId,
    TeamOutcome Choice,
    int VerdyGoals,
    int OpponentGoals,
    int? WinPercentage,
    int? DrawPercentage,
    int? LossPercentage);

/// <summary>
/// 自分の予想を入れる、または変える（作業指示書 3-2）。キックオフ以降、延期中、終了後は、入れることも変えることもできない
/// （判定は Domain の <see cref="MyPrediction"/>）。入れたときと変えたときは、変わった項目を監査ログに残して、まとめて1回で保存する。
/// 今と同じ内容なら、何もしない。
/// </summary>
public sealed class SaveMyPrediction(
    IMatchRepository matches,
    ITeamRepository teams,
    IMyPredictionRepository predictions,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    public async Task<Result<SaveKind>> ExecuteAsync(SaveMyPredictionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // 定義されていない3択は、プログラムの誤り（API の入口が、定義された名前を1つだけ受け付ける。作業指示書 3-3 の 5-5 への申し送り）。
        // 何かを変える前に止める
        if (!Enum.IsDefined(command.Choice))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "定義されていない3択（TeamOutcome）が入っています。");
        }

        var match = await matches.FindAsync(command.MatchId, cancellationToken);
        if (match is null)
        {
            return Result.Failure<SaveKind>(ApplicationErrors.MatchNotFound);
        }

        var score = TeamScore.Create(command.VerdyGoals, command.OpponentGoals);
        if (score.IsFailure)
        {
            return Result.Failure<SaveKind>(score.Error);
        }

        var percentages = ToPercentages(command.WinPercentage, command.DrawPercentage, command.LossPercentage);
        if (percentages.IsFailure)
        {
            return Result.Failure<SaveKind>(percentages.Error);
        }

        var existing = await predictions.FindByMatchAsync(match.Id, cancellationToken);
        return existing is null
            ? await CreateAsync(match, command.Choice, score.Value, percentages.Value, cancellationToken)
            : await ChangeAsync(existing, match, command.Choice, score.Value, percentages.Value, cancellationToken);
    }

    // ％は、3つとも入れるか、どれも入れないか
    private static Result<OutcomePercentages?> ToPercentages(int? win, int? draw, int? loss)
    {
        if (win is null && draw is null && loss is null)
        {
            return Result.Success<OutcomePercentages?>(null);
        }

        if (win is null || draw is null || loss is null)
        {
            return Result.Failure<OutcomePercentages?>(ApplicationErrors.PercentagesIncomplete);
        }

        var created = OutcomePercentages.Create(win.Value, draw.Value, loss.Value);
        return created.IsSuccess
            ? Result.Success<OutcomePercentages?>(created.Value)
            : Result.Failure<OutcomePercentages?>(created.Error);
    }

    private async Task<Result<SaveKind>> CreateAsync(
        Match match,
        TeamOutcome choice,
        TeamScore score,
        OutcomePercentages? percentages,
        CancellationToken cancellationToken)
    {
        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<SaveKind>(ApplicationErrors.VerdyNotRegistered);
        }

        var created = MyPrediction.Create(match, verdyTeamId.Value, choice, score, percentages, clock);
        if (created.IsFailure)
        {
            return Result.Failure<SaveKind>(created.Error);
        }

        var prediction = created.Value;
        await predictions.AddAsync(prediction, cancellationToken);
        await auditLog.AddAsync(
            MyPredictionAudit.Entry(prediction, AuditAction.Created, prediction.EnteredAt, MyPredictionAudit.ItemsOf(prediction)),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(SaveKind.Created);
    }

    private async Task<Result<SaveKind>> ChangeAsync(
        MyPrediction prediction,
        Match match,
        TeamOutcome choice,
        TeamScore score,
        OutcomePercentages? percentages,
        CancellationToken cancellationToken)
    {
        var (choiceBefore, scoreBefore, percentagesBefore) = (prediction.Choice, prediction.PredictedScore, prediction.Percentages);
        var changed = prediction.Change(match, choice, score, percentages, clock);
        if (changed.IsFailure)
        {
            return Result.Failure<SaveKind>(changed.Error);
        }

        // record なので、値で比べる
        var items = new List<AuditItem>();
        if (prediction.Choice != choiceBefore)
        {
            items.Add(AuditItem.Choice);
        }

        if (prediction.PredictedScore != scoreBefore)
        {
            items.Add(AuditItem.PredictedScore);
        }

        if (prediction.Percentages != percentagesBefore)
        {
            items.Add(AuditItem.Percentages);
        }

        if (items.Count == 0)
        {
            return Result.Success(SaveKind.Unchanged);
        }

        await auditLog.AddAsync(MyPredictionAudit.Entry(prediction, AuditAction.Changed, prediction.UpdatedAt, items), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(SaveKind.Changed);
    }
}

internal static class MyPredictionAudit
{
    public static AuditEntry Entry(MyPrediction prediction, AuditAction action, DateTimeOffset occurredAt, IReadOnlyList<AuditItem> items) =>
        new(occurredAt, AuditTarget.MyPrediction, prediction.MatchId, action, items);

    /// <summary>予想に入っている項目（％は入れたときだけ）。入れたときと消したときに残す。</summary>
    public static IReadOnlyList<AuditItem> ItemsOf(MyPrediction prediction) => prediction.Percentages is null
        ? [AuditItem.Choice, AuditItem.PredictedScore]
        : [AuditItem.Choice, AuditItem.PredictedScore, AuditItem.Percentages];
}
