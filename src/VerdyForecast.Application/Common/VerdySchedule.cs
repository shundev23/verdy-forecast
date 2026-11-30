using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Common;

internal static class VerdySchedule
{
    /// <summary>
    /// ヴェルディの次の試合。予定の状態で、キックオフが今より後の、ヴェルディの試合のうち、いちばん早いもの（同じ日時なら、試合の ID の小さいほう）。
    /// キックオフちょうどの試合は、もう次の試合ではない（予想のロックと同じ境目）。延期中の試合は選ばない。
    /// 始まってから中断して日時を決め直した試合は選ぶ（予想はロックしたままだが、ヴェルディの次の試合であり、モデルの予想は作る。3-2c）。
    /// モデルの予想を作り直す段階と、画面 S1 で同じ決め方を使う。
    /// </summary>
    public static Match? NextMatch(IEnumerable<Match> schedule, TeamId verdyTeamId, DateTimeOffset now) =>
        schedule
            .Where(m => m.Status == MatchStatus.Scheduled && m.Kickoff.Utc > now && m.SideOf(verdyTeamId) is not null)
            .OrderBy(m => m.Kickoff.Utc)
            .ThenBy(m => m.Id.Value)
            .FirstOrDefault();
}
