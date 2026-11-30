using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Matches;

/// <summary>
/// 取得元での試合の状態（取り込みで使う。作業指示書 3-2c）。取得元ごとの表し方を、Application のポートの状態に直すのは Infrastructure（4-3）で、
/// それをこの5つに直すのは Application の取り込み（ImportSeason）。没収試合など、どれにも当てはまらない状態の試合は取り込まないので、ここにはない。
/// それぞれの状態で試合をどう変えるかは <see cref="MatchImport"/>。
/// </summary>
public enum SourceMatchStatus
{
    /// <summary>予定（まだ始まっていない）</summary>
    Scheduled,

    /// <summary>試合中（結果としては使わない。取り込みでは予定と同じに扱う）</summary>
    InProgress,

    /// <summary>延期・中止（始まっていない。日時を決め直す）</summary>
    Postponed,

    /// <summary>中断（始まってから止まった。日時を決め直す。予想はロックしたままにする）</summary>
    Suspended,

    /// <summary>終わった（90分のスコアが決まった）</summary>
    Finished,
}

/// <summary>
/// 取得元から受け取った試合1つの、状態、キックオフ、スコア（取り込みで、DB の試合に反映する前に確かめた値。作業指示書 3-2c）。
/// どの試合か（シーズンと両チーム）は、反映するときに <see cref="MatchImport"/> に渡す
/// （新しいチームは足したときに ID が決まるので、チームを足す前に、ここで値を確かめられるようにしている）。
/// </summary>
public sealed record SourceMatchState
{
    private SourceMatchState(SourceMatchStatus status, KickoffTime? kickoff, Score? score)
    {
        Status = status;
        Kickoff = kickoff;
        Score = score;
    }

    public SourceMatchStatus Status { get; }

    /// <summary>キックオフの日時。日時が決まっていなければ null（終わった試合では、いつもある）。</summary>
    public KickoffTime? Kickoff { get; }

    /// <summary>90分のスコア。終わった試合だけにあり、ほかは null（試合中や中断のときの途中のスコアは使わない）。</summary>
    public Score? Score { get; }

    /// <summary>
    /// 値を確かめて作る。終わった試合は、キックオフの日時と両チームの得点がそろっていて、キックオフが今より前のものだけ
    /// （取得元の誤りで、まだ始まっていない試合に結果が付いていても、取り込まない）。終わっていない試合のスコアは受け取っても使わない。
    /// </summary>
    /// <param name="status">取得元での状態。</param>
    /// <param name="kickoff">キックオフの日時。日時が決まっていなければ null。</param>
    /// <param name="score">90分のスコア。そろっていなければ null。</param>
    /// <param name="now">今の日時（取り込みで読んだ時刻）。</param>
    public static Result<SourceMatchState> Create(SourceMatchStatus status, KickoffTime? kickoff, Score? score, DateTimeOffset now)
    {
        Guard.Defined(status);
        if (status != SourceMatchStatus.Finished)
        {
            return Result.Success(new SourceMatchState(status, kickoff, score: null));
        }

        if (kickoff is null)
        {
            return Result.Failure<SourceMatchState>(ImportErrors.FinishedWithoutKickoff);
        }

        if (score is null)
        {
            return Result.Failure<SourceMatchState>(ImportErrors.FinishedWithoutScore);
        }

        return kickoff.Utc < now
            ? Result.Success(new SourceMatchState(status, kickoff, score))
            : Result.Failure<SourceMatchState>(ImportErrors.FinishedBeforeKickoff);
    }
}
