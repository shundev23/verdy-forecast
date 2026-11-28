namespace VerdyForecast.Application.Ports;

/// <summary>
/// 処理済みのメッセージの記録（ProcessedMessages。同じメッセージの二重処理の防止。脅威モデルの T21）。
/// 処理済みのメッセージが届いたら、処理はせずに、次の段階のメッセージだけを送り直す（<see cref="IEventPublisher"/>）。
/// </summary>
public interface IProcessedMessageStore
{
    Task<bool> IsProcessedAsync(Guid messageId, CancellationToken cancellationToken);

    /// <summary>
    /// 処理済みとして記録する。保存は、その処理の書き込みと一緒に <see cref="IUnitOfWork"/> で行う（片方だけが残らないように）。
    /// 同じメッセージを同時に2回処理したときは、保存のときに片方が失敗する（実装で、メッセージの ID を重ならないようにする）。
    /// 失敗した側はキューから再び届き、そのときは処理済みとして扱われる。
    /// </summary>
    Task MarkProcessedAsync(Guid messageId, DateTimeOffset processedAt, CancellationToken cancellationToken);
}
