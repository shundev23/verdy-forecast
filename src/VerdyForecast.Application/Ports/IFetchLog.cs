namespace VerdyForecast.Application.Ports;

/// <summary>取得を試した記録の1件（FetchLogs）。</summary>
/// <param name="Source">取得元の名前。</param>
/// <param name="AttemptedAt">試した日時（UTC）。</param>
/// <param name="ErrorCode">
/// 失敗したときのエラーの Code（<see cref="PortErrors"/>。取得から形式の確認までが、例外や取り消しで止まったときは import.interrupted）。
/// 取れたとき（取得元から、形式の正しいデータを受け取れたとき）は null。
/// </param>
public sealed record FetchAttempt(string Source, DateTimeOffset AttemptedAt, string? ErrorCode);

/// <summary>
/// 試合結果の取得を試した記録（FetchLogs）を読む。取得元が止まっているときに、前回までのデータで表示して「データが古い」と知らせるため
/// （security.md の A10）。1回の取り込みで1件（取得元の実装のリトライの回数は入らない）。
/// 「取れた」は、取得元から形式の正しいデータを受け取れたことで、取り込んだ変更を保存できたことではない
/// （取り込みのあとの段階の失敗は、ユースケースの失敗と、ログとアラートで気づく。作業指示書 3-2c）。
/// 記録を足すメソッドを持たないので、画面の取得（S7「データの状況」）には、こちらだけを渡す（記録を足す <see cref="IFetchLog.RecordAsync"/> は、
/// <see cref="IUnitOfWork"/> を通さずにすぐ保存するので、画面の取得が誤って書いても、保存の回数では気づけないため。作業指示書 3-2d）。
/// S7 の失敗の有無は、最後に試した記録と最後に取れた記録から出す。S7 の「無料枠の使用状況」は、この記録ではなく、
/// リトライも数える 4-3 の回数の記録から出す（<see cref="ISourceUsageReader"/>）。
/// </summary>
public interface IFetchLogReader
{
    /// <summary>
    /// その取得元で、最後に取れた記録（一度も取れていなければ null）。足した順ではなく、試した日時で選ぶ
    /// （試した日時が同じ記録が2つあれば、あとから足したほう。4-1）。
    /// </summary>
    Task<FetchAttempt?> FindLastSuccessAsync(string source, CancellationToken cancellationToken);

    /// <summary>
    /// その取得元で、試した日時がいちばん新しい記録（成否にかかわらず。一度も試していなければ null）。足した順ではなく、試した日時で選ぶ
    /// （試した日時が同じ記録が2つあれば、あとから足したほう。4-1）。
    /// 試合後の処理で、同じタイマーの回のメッセージが取得元を1回だけ呼ぶために使う（作業指示書 3-2c-2）。画面 S7 の失敗の有無にも使う（3-2d）。
    /// </summary>
    Task<FetchAttempt?> FindLastAttemptAsync(string source, CancellationToken cancellationToken);
}

/// <summary>
/// 試合結果の取得を試した記録（FetchLogs）を足して、読む（試合結果の取り込みと、試合後の処理が使う）。
/// 読むメソッドは <see cref="IFetchLogReader"/> から受け継ぐ（実装は、両方とも同じクラスにする。作業指示書 3-2d の 4-1 への申し送り）。
/// </summary>
public interface IFetchLog : IFetchLogReader
{
    /// <summary>
    /// 記録を足す。取り込みの成否にかかわらず残すため、<see cref="IUnitOfWork"/> とは別に、すぐに保存する
    /// （実装は、リポジトリとは別の接続を使う）。
    /// </summary>
    Task RecordAsync(FetchAttempt attempt, CancellationToken cancellationToken);
}
