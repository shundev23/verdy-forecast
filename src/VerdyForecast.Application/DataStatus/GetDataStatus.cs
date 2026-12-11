using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.DataStatus;

/// <summary>画面 S7 に出す、キックオフを過ぎても終わっていない試合（J1 の試合すべてが対象。ヴェルディの試合に限らない）。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Season">シーズン。</param>
/// <param name="Kickoff">キックオフの日時（UTC。延期中の試合では、延期する前の日時）。</param>
/// <param name="Status">試合の状態（予定のまま、または延期中）。</param>
/// <param name="WasSuspended">始まってから中断した試合か。</param>
/// <param name="HomeTeamId">ホームのチーム。</param>
/// <param name="HomeTeamName">ホームのチームの名前。</param>
/// <param name="AwayTeamId">アウェイのチーム。</param>
/// <param name="AwayTeamName">アウェイのチームの名前。</param>
public sealed record UnfinishedMatch(
    MatchId MatchId,
    Season Season,
    DateTimeOffset Kickoff,
    MatchStatus Status,
    bool WasSuspended,
    TeamId HomeTeamId,
    Name HomeTeamName,
    TeamId AwayTeamId,
    Name AwayTeamName);

/// <summary>画面 S7（データの状況）。「データが古い」と「遅れ」の決まりは、7-2 で D14 と一緒に決めて、この取得に足す（今は日時だけを返す）。</summary>
/// <param name="Source">試合結果の取得元の名前。</param>
/// <param name="LastSuccessAt">最後に取れた日時（取得元から形式の正しいデータを受け取れた日時。一度も取れていなければ null）。</param>
/// <param name="LastAttemptAt">最後に試した日時（成否にかかわらず。一度も試していなければ null）。</param>
/// <param name="LastAttemptErrorCode">最後に試したときに失敗していれば、そのエラーの Code（取れたとき、まだ試していないときは null）。</param>
/// <param name="DailyUsage">取得元の1日ごとの呼び出しの回数と上限（直近の <see cref="GetDataStatus.UsageDays"/> 日のうち記録のある日。古い順）。</param>
/// <param name="UnfinishedMatches">キックオフを過ぎても終わっていない試合（キックオフの順。同じ日時なら試合の ID の順）。</param>
/// <param name="VerdyTeamMissing">
/// 試合があるのに、ヴェルディのチームが見つからないか（設定の誤りか、ヴェルディのいないシーズンだけを取り込んだ。このとき、画面 S1、S4、S5 の取得も
/// 失敗する）。まだ試合を取り込んでいなければ false（チームは取り込みで足すので、本番を始めたときに、設定の誤りと出さないように）。
/// </param>
public sealed record DataStatusView(
    string Source,
    DateTimeOffset? LastSuccessAt,
    DateTimeOffset? LastAttemptAt,
    string? LastAttemptErrorCode,
    IReadOnlyList<DailyUsage> DailyUsage,
    IReadOnlyList<UnfinishedMatch> UnfinishedMatches,
    bool VerdyTeamMissing);

/// <summary>
/// 画面 S7（データの状況）に、試合結果の取得の状況を出す（作業指示書 3-2d）。画面 S1 の「データが古い」も、この取得から出す。
/// 読むだけで、何も書き込まない。取得を試した記録は、記録を足すメソッドを持たない読むだけのポート（<see cref="IFetchLogReader"/>）で読む
/// （記録を足すメソッドはすぐに保存するので、画面の取得には渡さない）。取得元を呼んだ回数（使用状況）も、読むだけのポート（<see cref="ISourceUsageReader"/>）で読む。
/// 失敗を返さない（試合があるのにヴェルディのチームが見つからない設定の誤りも、状況の1つとして返す）。
/// 取り込みの食い違いは出さない（ログで確かめる。作業指示書 3-2d）。
/// </summary>
public sealed class GetDataStatus(
    IFetchLogReader fetchLog,
    ISourceUsageReader usage,
    IMatchRepository matches,
    ITeamRepository teams,
    MatchResultSourceSettings sourceSettings,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    /// <summary>使用状況を返す日数（評価手順書8章の、月1回の確認に足りるように）。</summary>
    public const int UsageDays = 31;

    public async Task<DataStatusView> ExecuteAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var source = sourceSettings.Name;
        var lastSuccess = await fetchLog.FindLastSuccessAsync(source, cancellationToken);
        var lastAttempt = await fetchLog.FindLastAttemptAsync(source, cancellationToken);
        var dailyUsage = await usage.ListRecentDaysAsync(source, UsageDays, cancellationToken);
        var schedule = await matches.ListAsync(cancellationToken);

        // 画面 S1、S4、S5 の取得が team.verdyNotRegistered で失敗するのと同じとき（試合があるのに、ヴェルディのチームがない）だけ、設定の誤りとする
        var verdyTeamMissing = schedule.Count > 0 && await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken) is null;

        // キックオフちょうどから、始まった試合として数える（予想のロックと同じ境目）
        var unfinished = schedule
            .Where(m => m.Status != MatchStatus.Finished && m.Kickoff.Utc <= now)
            .OrderBy(m => m.Kickoff.Utc)
            .ThenBy(m => m.Id.Value)
            .ToList();
        var teamsById = (await teams.ListAsync(cancellationToken)).ToDictionary(t => t.Id);

        return new DataStatusView(
            source,
            lastSuccess?.AttemptedAt,
            lastAttempt?.AttemptedAt,
            lastAttempt?.ErrorCode,
            [.. dailyUsage],
            [.. unfinished.Select(m => new UnfinishedMatch(
                m.Id,
                m.Season,
                m.Kickoff.Utc,
                m.Status,
                m.WasSuspended,
                m.HomeTeamId,
                NameOf(teamsById, m.HomeTeamId),
                m.AwayTeamId,
                NameOf(teamsById, m.AwayTeamId)))],
            verdyTeamMissing);
    }

    // 試合のチームは、チームの表にある（DB の外部キー）。ないのはデータかプログラムの誤り
    private static Name NameOf(Dictionary<TeamId, Team> teamsById, TeamId teamId) =>
        teamsById.GetValueOrDefault(teamId)?.Name
            ?? throw new InvalidOperationException("試合のチームが、チームの一覧にありません: " + teamId.Value);
}
