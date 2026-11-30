using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Home;

/// <summary>終わった試合の1行（あるチームから見た向き）。直近の試合と、相手との対戦成績で使う。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Kickoff">キックオフの日時（UTC）。</param>
/// <param name="Season">シーズン（昇格したチームでは、古いシーズンの試合が入ることがあるので、画面で分かるように付ける）。</param>
/// <param name="Side">そのチームが、ホームとアウェイのどちらだったか。</param>
/// <param name="OpponentId">相手のチーム。</param>
/// <param name="OpponentName">相手のチームの名前。</param>
/// <param name="Score">そのチームから見たスコア（90分）。</param>
public sealed record PastMatchRow(
    MatchId MatchId,
    DateTimeOffset Kickoff,
    Season Season,
    Side Side,
    TeamId OpponentId,
    Name OpponentName,
    TeamScore Score)
{
    /// <summary>そのチームから見た結果。</summary>
    public TeamOutcome Outcome => Score.Outcome;
}

/// <summary>相手との過去の対戦成績（ヴェルディから見た向き。DB にある J1 の終わった試合すべて）。</summary>
/// <param name="Wins">勝った数。</param>
/// <param name="Draws">引き分けた数。</param>
/// <param name="Losses">負けた数。</param>
/// <param name="GoalsFor">ヴェルディの得点の合計。</param>
/// <param name="GoalsAgainst">相手の得点の合計。</param>
/// <param name="Matches">試合（新しい順）。</param>
public sealed record HeadToHeadRecord(int Wins, int Draws, int Losses, int GoalsFor, int GoalsAgainst, IReadOnlyList<PastMatchRow> Matches);

/// <summary>次の試合の、自分の予想の要約（中身は画面 S2 で見る）。</summary>
/// <param name="Choice">3択（勝ち・分け・負け）。</param>
/// <param name="PredictedScore">予想スコア（ヴェルディから見た向き）。</param>
/// <param name="ModelRevealed">モデルの予想を、もう見せたか（見せたあとは、画面で「もう一度見る」にする）。</param>
public sealed record MyPredictionSummary(TeamOutcome Choice, TeamScore PredictedScore, bool ModelRevealed);

/// <summary>
/// 画面 S1（ホーム）の次の試合。モデルの予想は入れない（「モデルの予想を見る」操作で返す。脅威モデルの T11）。
/// </summary>
/// <param name="MatchId">次の試合。</param>
/// <param name="Kickoff">キックオフの日時（UTC）。</param>
/// <param name="Season">シーズン。</param>
/// <param name="VerdySide">ヴェルディが、ホームとアウェイのどちらか。</param>
/// <param name="OpponentId">相手のチーム。</param>
/// <param name="OpponentName">相手のチームの名前。</param>
/// <param name="IsOpenForPredictions">
/// 今、予想を入れたり変えたりできるか。次の試合は、ふつうは入れられるが、始まってから中断して日時を決め直した試合は、
/// 次の試合になってもロックしたまま（3-2c。画面は、入れる案内を出さずに、理由を出す。6-3）。
/// </param>
/// <param name="MyPrediction">自分の予想。まだ入れていなければ null（入れるまで、モデルの予想は見られない）。</param>
/// <param name="VerdyRecentMatches">ヴェルディの直近の試合（新しい順に、最大5試合）。</param>
/// <param name="OpponentRecentMatches">相手の直近の試合（新しい順に、最大5試合）。</param>
/// <param name="HeadToHead">相手との過去の対戦成績。</param>
public sealed record NextMatchView(
    MatchId MatchId,
    DateTimeOffset Kickoff,
    Season Season,
    Side VerdySide,
    TeamId OpponentId,
    Name OpponentName,
    bool IsOpenForPredictions,
    MyPredictionSummary? MyPrediction,
    IReadOnlyList<PastMatchRow> VerdyRecentMatches,
    IReadOnlyList<PastMatchRow> OpponentRecentMatches,
    HeadToHeadRecord HeadToHead);

/// <summary>
/// 画面 S1（ホーム）に、ヴェルディの次の試合を出す（作業指示書 3-2b-2）。読むだけで、何も書き込まない。
/// モデルの出力（予想、Elo、期待得点）は読まず、返さない。モデルの予想は「モデルの予想を見る」操作で返す
/// （脅威モデルの T11。依存ルールのテストの ScreenReadTests でも確かめる）。
/// 直近の試合は、両チームの終わった試合を新しい順に5試合まで（シーズンをまたぐ。DB にあるのは J1 の試合だけ）。
/// 相手との対戦成績は、DB にある J1 の終わった試合すべてから出す（作業指示書の 3-2b で決めたこと）。
/// 始まってから中断して日時を決め直した試合も、次の試合として返す（予想はロックしたままなので、入れられるかも返す。3-2c）。
/// 次の試合がない（シーズンオフ、まだ何も取り込んでいない）ときは、失敗にせず null を返す。
/// 試合があるのにヴェルディのチームが見つからないのは、設定の誤りなので失敗にする（予想を作り直す段階と同じ）。
/// </summary>
public sealed class GetNextMatch(
    IMatchRepository matches,
    ITeamRepository teams,
    IMyPredictionRepository predictions,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    /// <summary>直近の試合を出す数（両チームそれぞれ）。</summary>
    public const int RecentMatchCount = 5;

    public async Task<Result<NextMatchView?>> ExecuteAsync(CancellationToken cancellationToken)
    {
        var schedule = await matches.ListAsync(cancellationToken);
        if (schedule.Count == 0)
        {
            return Result.Success<NextMatchView?>(null);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<NextMatchView?>(ApplicationErrors.VerdyNotRegistered);
        }

        // 次の試合と、予想を入れられるかを、同じ時刻で決める（キックオフの瞬間に読み直すと、食い違うことがあるため）
        var verdy = verdyTeamId.Value;
        var now = clock.GetUtcNow();
        var next = VerdySchedule.NextMatch(schedule, verdy, now);
        if (next is null)
        {
            return Result.Success<NextMatchView?>(null);
        }

        // 次の試合は、ヴェルディの試合だけから選んでいる
        var verdySide = next.SideOf(verdy)!.Value;
        var opponent = verdySide == Side.Home ? next.AwayTeamId : next.HomeTeamId;
        var names = (await teams.ListAsync(cancellationToken)).ToDictionary(t => t.Id, t => t.Name);
        var prediction = await predictions.FindByMatchAsync(next.Id, cancellationToken);

        // 新しい順（同じ日時なら、試合の ID の大きいほうが先）
        var finished = schedule
            .Where(m => m.Status == MatchStatus.Finished)
            .OrderByDescending(m => m.Kickoff.Utc)
            .ThenByDescending(m => m.Id.Value)
            .ToList();

        return Result.Success<NextMatchView?>(new NextMatchView(
            next.Id,
            next.Kickoff.Utc,
            next.Season,
            verdySide,
            opponent,
            NameOf(names, opponent),
            next.IsOpenForPredictions(new InstantClock(now)),
            prediction is null ? null : new MyPredictionSummary(prediction.Choice, prediction.PredictedScore, prediction.ModelRevealedAt is not null),
            RecentMatches(finished, verdy, names),
            RecentMatches(finished, opponent, names),
            HeadToHead(finished, verdy, opponent, names)));
    }

    private static List<PastMatchRow> RecentMatches(List<Match> finished, TeamId team, Dictionary<TeamId, Name> names) =>
        [.. finished.Where(m => m.SideOf(team) is not null).Take(RecentMatchCount).Select(m => RowFor(m, team, names))];

    private static HeadToHeadRecord HeadToHead(List<Match> finished, TeamId verdy, TeamId opponent, Dictionary<TeamId, Name> names)
    {
        List<PastMatchRow> rows = [.. finished
            .Where(m => m.SideOf(verdy) is not null && m.SideOf(opponent) is not null)
            .Select(m => RowFor(m, verdy, names))];
        return new HeadToHeadRecord(
            rows.Count(r => r.Outcome == TeamOutcome.Win),
            rows.Count(r => r.Outcome == TeamOutcome.Draw),
            rows.Count(r => r.Outcome == TeamOutcome.Loss),
            rows.Sum(r => r.Score.GoalsFor),
            rows.Sum(r => r.Score.GoalsAgainst),
            rows);
    }

    // 終わった試合なので、スコアがある
    private static PastMatchRow RowFor(Match match, TeamId team, Dictionary<TeamId, Name> names)
    {
        var side = match.SideOf(team)!.Value;
        var opponent = side == Side.Home ? match.AwayTeamId : match.HomeTeamId;
        return new PastMatchRow(match.Id, match.Kickoff.Utc, match.Season, side, opponent, NameOf(names, opponent), match.Score!.ToTeamScore(side));
    }

    // 試合のチームは、チームの表にある（DB の外部キー）。ないのは、データかプログラムの誤り
    private static Name NameOf(Dictionary<TeamId, Name> names, TeamId team) =>
        names.TryGetValue(team, out var name)
            ? name
            : throw new InvalidOperationException("試合のチームが、チームの一覧にありません: " + team.Value);
}
