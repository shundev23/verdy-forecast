namespace VerdyForecast.Application.Ports;

/// <summary>取得元の1日の、呼び出しの回数（画面 S7 の使用状況）。</summary>
/// <param name="DayStart">その日の始まり（UTC。日の区切りは日本時間の0時なので、前の日の 15:00 UTC。画面に区切りを出すため）。</param>
/// <param name="Calls">その日に取得元を呼んだ回数（リトライも、手で呼んだ取り込みも数える）。</param>
/// <param name="Limit">その日の上限（設定の1日の回数。作業指示書の「4-3 の方針で決めたこと」。上限に達したら、その日はもう呼ばない）。</param>
public sealed record DailyUsage(DateTimeOffset DayStart, int Calls, int Limit);

/// <summary>
/// 取得元を呼んだ回数の記録を読む（画面 S7 の使用状況。作業指示書 3-2d）。回数を数えて記録するのは、取得元のクライアント（4-3c）で、
/// このポートは読むだけ（画面の取得に、書き込みのできるポートを渡さないため）。実装は 4-3c（回数は、Functions のインスタンスをまたいで、
/// API からも読めるところに残す）。日の区切りは日本時間の0時で、上限で止める判定と同じ区切りにする（作業指示書の「4-3 の方針で決めたこと」）。
/// </summary>
public interface ISourceUsageReader
{
    /// <summary>
    /// その取得元の、今日（日本時間の0時で区切った日）までの直近の days 日のうち、記録のある日の回数（日付の古い順）。
    /// 試合結果の取得を試した記録（<see cref="IFetchLogReader"/>）とは別の記録（こちらはリトライも数える）。
    /// </summary>
    Task<IReadOnlyList<DailyUsage>> ListRecentDaysAsync(string source, int days, CancellationToken cancellationToken);
}
