namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>
/// 処理済みのメッセージ（ProcessedMessages。同じメッセージの二重処理の防止。脅威モデルの T21）。メッセージの ID が主キーで、
/// その処理の書き込みと同じ保存で足す。足すだけで、変えず、消さない。
/// </summary>
internal sealed class ProcessedMessageRow
{
    public required Guid MessageId { get; init; }

    /// <summary>処理した日時（UTC）。</summary>
    public required DateTimeOffset ProcessedAt { get; init; }
}
