namespace VerdyForecast.Application.Ports;

/// <summary>取得元の1日の、呼び出しの回数（画面 S7 の無料枠の使用状況）。</summary>
/// <param name="DayStart">その日の始まり（UTC。取得元が回数を数える日の区切り。画面に区切りを出すため）。</param>
/// <param name="Calls">その日に取得元を呼んだ回数（リトライも、手で呼んだ取り込みも数える）。</param>
/// <param name="Limit">その日の上限（取得元の無料枠の1日の回数）。</param>
public sealed record DailyUsage(DateTimeOffset DayStart, int Calls, int Limit);

/// <summary>
/// 取得元を呼んだ回数の記録を読む（画面 S7 の無料枠の使用状況。作業指示書 3-2d）。回数を数えて記録するのは、4-3 の取得元のクライアントで、
/// このポートは読むだけ（画面の取得に、書き込みのできるポートを渡さないため）。実装は 4-3（回数は、Functions のインスタンスをまたいで、
/// API からも読めるところに残す）。日の区切りは、取得元が回数を数える区切りに合わせる（上限で止める判定と同じ区切り。4-3 で確かめる）。
/// </summary>
public interface ISourceUsageReader
{
    /// <summary>
    /// その取得元の、今日（取得元の日の区切りで）までの直近の days 日のうち、記録のある日の回数（日付の古い順）。
    /// 試合結果の取得を試した記録（<see cref="IFetchLogReader"/>）とは別の記録（こちらはリトライも数える）。
    /// </summary>
    Task<IReadOnlyList<DailyUsage>> ListRecentDaysAsync(string source, int days, CancellationToken cancellationToken);
}
