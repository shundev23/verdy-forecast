using Microsoft.EntityFrameworkCore;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Evaluation;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Infrastructure.Persistence.Rows;

namespace VerdyForecast.Infrastructure.Persistence.Repositories;

/// <summary>
/// 試合ごとの答え合わせの結果の保存と取得（3-1 のポートの約束）。置き換えたあとの一覧は、保存の前でも新しい行だけを返す。
/// 置き換えは、その試合の行を読み込んでから、変更の追跡の中の行を消して、新しい行を足す（レーティングの記録と同じ。
/// 同じキーの「消して足す」は、変わった列だけの UPDATE になる）。
/// </summary>
internal sealed class EvaluationRepository(VerdyForecastDbContext db) : IEvaluationRepository
{
    // ポートは並びの順を決めていない。毎回同じ順にするため、試合の ID と対象の順に並べる
    public async Task<IReadOnlyList<MatchEvaluation>> ListAsync(CancellationToken cancellationToken)
    {
        await db.Evaluations.LoadAsync(cancellationToken);
        return [.. db.Evaluations.Local.OrderBy(r => r.MatchId.Value).ThenBy(r => r.Subject).Select(ToDomain)];
    }

    public async Task ReplaceForMatchAsync(MatchId matchId, IReadOnlyList<MatchEvaluation> evaluations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evaluations);

        // ほかの試合の結果（プログラムの誤り）は、変更の追跡を変える前に断る（ほかの試合の行を消したり足したりしない）
        if (evaluations.Any(evaluation => evaluation is null || evaluation.MatchId != matchId))
        {
            throw new ArgumentException("null か、ほかの試合の結果が入っています。", nameof(evaluations));
        }

        EvaluationRow[] rows = [.. evaluations.Select(ToRow)];
        await db.Evaluations.Where(r => r.MatchId == matchId).LoadAsync(cancellationToken);
        db.Evaluations.RemoveRange([.. db.Evaluations.Local.Where(r => r.MatchId == matchId)]);
        await db.Evaluations.AddRangeAsync(rows, cancellationToken);
    }

    private static EvaluationRow ToRow(MatchEvaluation evaluation) => new()
    {
        MatchId = evaluation.MatchId,
        Subject = evaluation.Subject,
        Rps = evaluation.Evaluation.Outcome.Rps,
        Brier = evaluation.Evaluation.Outcome.Brier,
        LogLoss = evaluation.Evaluation.Outcome.LogLoss,
        Hit = evaluation.Evaluation.Outcome.Hit,
        ExactScore = evaluation.Evaluation.Score?.ExactScore,
        GoalDifference = evaluation.Evaluation.Score?.GoalDifference,
        ModelVersionName = evaluation.Forecast?.ModelVersionName,
        ForecastCreatedAt = evaluation.Forecast?.CreatedAt,
        ForecastDataAsOf = evaluation.Forecast?.DataAsOf,
    };

    // そろうか全部空かは DB の CHECK で守る。片方だけの行は、決まりに合わない行として例外にする（0 や false で埋めない）
    private static MatchEvaluation ToDomain(EvaluationRow row)
    {
        PredictedScoreResult? score = (row.ExactScore, row.GoalDifference) switch
        {
            (bool exactScore, bool goalDifference) => new PredictedScoreResult(exactScore, goalDifference),
            (null, null) => null,
            _ => throw new InvalidOperationException("予想スコアの一致の列が、片方だけ入っています。"),
        };
        UsedForecast? forecast = (row.ModelVersionName, row.ForecastCreatedAt, row.ForecastDataAsOf) switch
        {
            (Name name, DateTimeOffset createdAt, DateTimeOffset dataAsOf) => new UsedForecast(name, createdAt, dataAsOf),
            (null, null, null) => null,
            _ => throw new InvalidOperationException("使った予想の列が、一部だけ入っています。"),
        };
        return new MatchEvaluation(
            row.MatchId,
            row.Subject,
            new PredictionEvaluation(new ForecastScores(row.Rps, row.Brier, row.LogLoss, row.Hit), score),
            forecast);
    }
}
