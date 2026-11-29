using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Ports;

/// <summary>監査ログに残す変更の対象。</summary>
public enum AuditTarget
{
    /// <summary>自分の予想</summary>
    MyPrediction,

    /// <summary>試合後のレビュー（出場の記録、採点、MVP、タグ、メモ、スタッツ）</summary>
    MatchReview,
}

/// <summary>変更の種類。</summary>
public enum AuditAction
{
    /// <summary>入れた</summary>
    Created,

    /// <summary>変えた</summary>
    Changed,

    /// <summary>消した</summary>
    Deleted,
}

/// <summary>変わった項目。値は入れない（メモの本文を入れないため、ほかの項目もそろえる）。</summary>
public enum AuditItem
{
    /// <summary>自分の予想の3択</summary>
    Choice,

    /// <summary>自分の予想スコア</summary>
    PredictedScore,

    /// <summary>自分の予想の％</summary>
    Percentages,

    /// <summary>出場の記録</summary>
    Appearances,

    /// <summary>採点</summary>
    Ratings,

    /// <summary>MVP</summary>
    Mvp,

    /// <summary>戦術タグ</summary>
    Tags,

    /// <summary>メモ（変わったことだけを残し、本文は入れない）</summary>
    Memo,

    /// <summary>スタッツ（3-2 で追加。保存する値が変わらないよう、最後に足す）</summary>
    Stats,
}

/// <summary>監査ログの1件。項目は列挙型なので、値やメモの本文は入らない。</summary>
/// <param name="OccurredAt">変更した日時（UTC）。</param>
/// <param name="Target">変更の対象。</param>
/// <param name="MatchId">対象の試合。</param>
/// <param name="Action">変更の種類。</param>
/// <param name="ChangedItems">変わった項目。</param>
public sealed record AuditEntry(DateTimeOffset OccurredAt, AuditTarget Target, MatchId MatchId, AuditAction Action, IReadOnlyList<AuditItem> ChangedItems);

/// <summary>予想・採点・レビューの変更の記録（AuditLogs。security.md の A08。脅威モデルの T14）。</summary>
public interface IAuditLog
{
    /// <summary>記録を足す。保存は、その変更と一緒に <see cref="IUnitOfWork"/> で行う。</summary>
    Task AddAsync(AuditEntry entry, CancellationToken cancellationToken);
}
