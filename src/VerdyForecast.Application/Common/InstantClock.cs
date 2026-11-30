namespace VerdyForecast.Application.Common;

/// <summary>
/// 一度読んだ時刻を返し続ける時計（1回の取得の中で、判定の時刻をそろえる。キックオフの瞬間に読み直すと、判定が食い違うことがあるため）。
/// 画面 S1、S2、S5 の取得で使う。
/// </summary>
internal sealed class InstantClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
