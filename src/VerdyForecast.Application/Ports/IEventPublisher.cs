using VerdyForecast.Domain.Matches;

namespace VerdyForecast.Application.Ports;

/// <summary>試合後の処理の段階（スキルの architecture.md「試合後の処理の流れ」）。メッセージを受けた側が、次の処理をする。</summary>
public enum MatchEventType
{
    /// <summary>試合が終わった（次は、結果の取り込み）</summary>
    MatchFinished,

    /// <summary>結果を取り込んだ（次は、レーティングと予想の計算し直し）</summary>
    ResultImported,

    /// <summary>レーティングと予想を計算し直した（次は、答え合わせ）</summary>
    RatingsRecalculated,
}

/// <summary>試合後の処理のメッセージ。個人のデータ（予想、採点、メモ）は入れない（脅威モデルの T23）。</summary>
/// <param name="MessageId">
/// メッセージの ID（二重処理の防止に使う）。次の段階のメッセージの ID は、受け取ったメッセージの ID と次の段階から決まる値にする
/// （何度送り直しても同じ ID になるように）。
/// </param>
/// <param name="Type">処理の段階。</param>
/// <param name="MatchId">試合。</param>
/// <param name="OccurredAt">起きた日時（UTC）。</param>
public sealed record MatchEventMessage(Guid MessageId, MatchEventType Type, MatchId MatchId, DateTimeOffset OccurredAt);

/// <summary>試合後の処理のメッセージを送る（実装は Storage のキュー）。</summary>
public interface IEventPublisher
{
    /// <summary>
    /// 送る。送るのは、その処理の書き込みを <see cref="IUnitOfWork"/> で保存したあと。
    /// 保存してから送るまでの間に失敗すると、元のメッセージが再び届く。そのときは処理済み（<see cref="IProcessedMessageStore"/>）なので、
    /// 処理はせずに、次の段階のメッセージだけを送り直す。次のメッセージの ID は毎回同じになるので、受け取った側で二重処理にならない。
    /// </summary>
    Task PublishAsync(MatchEventMessage message, CancellationToken cancellationToken);
}
