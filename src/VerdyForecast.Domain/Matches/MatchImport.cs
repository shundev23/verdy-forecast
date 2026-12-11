using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Domain.Matches;

/// <summary>取得元の値を、取り込み済みの試合に反映した結果。</summary>
/// <param name="Changed">試合を変えたか（保存が要るか）。</param>
/// <param name="Discrepancy">取り込み済みの値と食い違って、反映しなかったこと（<see cref="ImportErrors"/>。ログに出す）。なければ null。</param>
public sealed record MatchImportResult(bool Changed, DomainError? Discrepancy);

/// <summary>
/// 試合結果の取り込みで、取得元の試合1つを DB の試合に反映する決まり（作業指示書 3-2c）。
/// <list type="bullet">
/// <item>シーズンかホームかアウェイが、取り込み済みの試合と違うときは、何も変えずに食い違いとして返す（ホームとアウェイが入れ替わったまま結果を記録すると、スコアが逆になるため）。</item>
/// <item>終わった試合は、スコアの訂正だけを反映する。キックオフと状態は変えず、取得元と違えば食い違いとして返す（自分で直す）。</item>
/// <item>終わっていない試合は、キックオフの変更を結果より先に反映する（終わった試合は日時を変えられないので、先に結果を記録すると、早まったキックオフが残らない）。</item>
/// <item>延期中の試合は、予定・試合中・終わったと届いたら、日時が同じでも決め直す（延期からは、日時を決め直さないと戻れないため）。</item>
/// <item>日時が決まっていない（キックオフが null）と届いたら、中断なら中断、ほかは延期にする（古い日時で予想のロックが動かないように。キックオフを過ぎた予定の試合が、予定か試合中のまま null になったときは、下の T33 の守りで止める）。</item>
/// <item>中断と届いたら、中断の印を付ける（<see cref="Match.WasSuspended"/>。予想はロックしたままになり、答え合わせからも外れる）。</item>
/// <item>キックオフを過ぎた予定の試合のキックオフが、延期や中断にならずに（予定か試合中のまま）後ろに動いたか、決まっていない（null）になったら、何も変えずに食い違いとして返す（予想を入れ直せる状態に戻さないため。脅威モデルの T33。null も止めるのは、延期にしたあとで後ろの日時に決め直されると、取得元が延期と言わないまま、予想を入れ直せる状態に戻るため。終わったと届いたら、結果を記録するために動かす。それまでロックしたままなので、後出しにはならない）。</item>
/// </list>
/// </summary>
public static class MatchImport
{
    /// <summary>
    /// 取り込んでいない試合を、取得元の値から作る。日時が決まっていない試合は作らない（<see cref="ImportErrors.KickoffUndecided"/>）。
    /// ホームとアウェイが同じチームなら失敗する（<see cref="MatchErrors.SameTeams"/>）。
    /// </summary>
    public static Result<Match> Create(Season season, TeamId homeTeamId, TeamId awayTeamId, SourceMatchState source)
    {
        ArgumentNullException.ThrowIfNull(season);
        ArgumentNullException.ThrowIfNull(source);
        if (source.Kickoff is null)
        {
            return Result.Failure<Match>(ImportErrors.KickoffUndecided);
        }

        var scheduled = Match.Schedule(season, source.Kickoff, homeTeamId, awayTeamId);
        if (scheduled.IsSuccess)
        {
            ApplyToUnfinished(scheduled.Value, source);
        }

        return scheduled;
    }

    /// <summary>取り込み済みの試合に、取得元の値を反映する（決まりは、このクラスの説明のとおり）。</summary>
    /// <param name="match">取り込み済みの試合。</param>
    /// <param name="season">取得元の試合のシーズン。</param>
    /// <param name="homeTeamId">取得元の試合のホーム。</param>
    /// <param name="awayTeamId">取得元の試合のアウェイ。</param>
    /// <param name="source">取得元の試合の状態、キックオフ、スコア。</param>
    /// <param name="now">今の日時（取り込みで読んだ時刻。キックオフを過ぎたかの判定に使う。キックオフちょうどは過ぎたとみなす）。</param>
    public static MatchImportResult Apply(Match match, Season season, TeamId homeTeamId, TeamId awayTeamId, SourceMatchState source, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(season);
        ArgumentNullException.ThrowIfNull(source);
        if (match.Season != season || match.HomeTeamId != homeTeamId || match.AwayTeamId != awayTeamId)
        {
            return new MatchImportResult(Changed: false, ImportErrors.DifferentMatch);
        }

        if (match.Status == MatchStatus.Finished)
        {
            return ApplyToFinished(match, source);
        }

        return MovesLaterAfterKickoff(match, source, now)
            ? new MatchImportResult(Changed: false, ImportErrors.KickoffMovedLaterAfterKickoff)
            : new MatchImportResult(ApplyToUnfinished(match, source), Discrepancy: null);
    }

    // キックオフを過ぎた予定の試合のキックオフが、予定か試合中のまま、後ろに動いたか、決まっていない（null）になったか（脅威モデルの T33）。
    // 延期と中断は、日時を決め直す正しい道なので止めない。早まったときは、どちらにしてもロックしたままなので止めない
    private static bool MovesLaterAfterKickoff(Match match, SourceMatchState source, DateTimeOffset now) =>
        match.Status == MatchStatus.Scheduled
        && match.Kickoff.Utc <= now
        && source.Status is SourceMatchStatus.Scheduled or SourceMatchStatus.InProgress
        && (source.Kickoff is null || source.Kickoff.Utc > match.Kickoff.Utc);

    // 終わった試合は、スコアの訂正だけを反映する
    private static MatchImportResult ApplyToFinished(Match match, SourceMatchState source)
    {
        if (source.Status != SourceMatchStatus.Finished)
        {
            return new MatchImportResult(Changed: false, ImportErrors.FinishedNotFinishedInSource);
        }

        var changed = false;
        if (source.Score != match.Score)
        {
            Succeeded(match.RecordResult(source.Score!));
            changed = true;
        }

        return new MatchImportResult(changed, source.Kickoff == match.Kickoff ? null : ImportErrors.FinishedKickoffDiffers);
    }

    // 終わっていない試合（取り込んで作ったばかりの試合も）。変えたら true
    private static bool ApplyToUnfinished(Match match, SourceMatchState source)
    {
        var kickoff = source.Kickoff;
        if (kickoff is null)
        {
            // 終わった試合には、いつも日時がある（SourceMatchState で確かめている）
            return source.Status == SourceMatchStatus.Suspended ? Suspend(match) : Postpone(match);
        }

        // 日時を先に決め直してから、延期・中断・結果を記録する。決め直すと予定の状態に戻るので、
        // 日時が変わったときは、そのあと延期や中断に戻したことで「変えた」になる
        switch (source.Status)
        {
            case SourceMatchStatus.Postponed:
                MoveKickoff(match, kickoff);
                return Postpone(match);
            case SourceMatchStatus.Suspended:
                MoveKickoff(match, kickoff);
                return Suspend(match);
            case SourceMatchStatus.Finished:
                ReturnToScheduled(match, kickoff);
                Succeeded(match.RecordResult(source.Score!));
                return true;
            default:
                // 予定と試合中
                return ReturnToScheduled(match, kickoff);
        }
    }

    // 日時が変わったときだけ決め直す（決め直すと予定の状態に戻るので、呼ぶ側で延期や中断に戻す）
    private static void MoveKickoff(Match match, KickoffTime kickoff)
    {
        if (match.Kickoff != kickoff)
        {
            Succeeded(match.Reschedule(kickoff));
        }
    }

    // 予定の状態にする。延期中なら、日時が同じでも決め直す
    private static bool ReturnToScheduled(Match match, KickoffTime kickoff)
    {
        if (match.Status == MatchStatus.Scheduled && match.Kickoff == kickoff)
        {
            return false;
        }

        Succeeded(match.Reschedule(kickoff));
        return true;
    }

    private static bool Postpone(Match match)
    {
        if (match.Status == MatchStatus.Postponed)
        {
            return false;
        }

        Succeeded(match.Postpone());
        return true;
    }

    private static bool Suspend(Match match)
    {
        if (match.Status == MatchStatus.Postponed && match.WasSuspended)
        {
            return false;
        }

        Succeeded(match.Suspend());
        return true;
    }

    // 終わっていない試合の延期や日時の変更、結果の記録は、失敗しない（失敗したら、この決まりの誤り）
    private static void Succeeded(Result result)
    {
        if (result.IsFailure)
        {
            throw new InvalidOperationException("試合の取り込みの決まりの誤りです。エラー: " + result.Error.Code);
        }
    }
}
