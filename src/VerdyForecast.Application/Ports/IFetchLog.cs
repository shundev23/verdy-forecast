namespace VerdyForecast.Application.Ports;

/// <summary>取得を試した記録の1件（FetchLogs）。</summary>
/// <param name="Source">取得元の名前。</param>
/// <param name="AttemptedAt">試した日時（UTC）。</param>
/// <param name="ErrorCode">失敗したときのエラーの Code（<see cref="PortErrors"/>）。取れたときは null。</param>
public sealed record FetchAttempt(string Source, DateTimeOffset AttemptedAt, string? ErrorCode);

/// <summary>
/// 試合結果の取得を試した記録（FetchLogs）。取得元が止まっているときに、前回までのデータで表示して「データが古い」と知らせるため
/// （security.md の A10）。失敗の有無と1日の回数（画面 S7「データの状況」）のメソッドは、そのユースケースを作るときに足す。
/// </summary>
public interface IFetchLog
{
    /// <summary>
    /// 記録を足す。取り込みの成否にかかわらず残すため、<see cref="IUnitOfWork"/> とは別に、すぐに保存する
    /// （実装は、リポジトリとは別の接続を使う）。
    /// </summary>
    Task RecordAsync(FetchAttempt attempt, CancellationToken cancellationToken);

    /// <summary>その取得元で、最後に取れた記録（一度も取れていなければ null）。</summary>
    Task<FetchAttempt?> FindLastSuccessAsync(string source, CancellationToken cancellationToken);
}
