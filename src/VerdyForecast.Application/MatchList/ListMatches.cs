using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Predictions;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.MatchList;

/// <summary>画面 S5 の1行に出す、自分の予想の要約。</summary>
/// <param name="Choice">3択（ヴェルディから見た勝ち・分け・負け）。</param>
/// <param name="PredictedScore">予想スコア（ヴェルディから見た向き）。</param>
/// <param name="ModelRevealed">モデルの予想を見たか（キックオフのあとに見たときも含む。「もう一度見る」を出すため）。</param>
/// <param name="ChangedAfterModelRevealed">モデルの予想を見たあとに、予想を変えたか（見せたときの写しと比べる）。</param>
public sealed record MatchListPrediction(TeamOutcome Choice, TeamScore PredictedScore, bool ModelRevealed, bool ChangedAfterModelRevealed);

/// <summary>画面 S5 の1行に出す、MVP。</summary>
/// <param name="PlayerId">選手。</param>
/// <param name="Name">選手の名前（名簿の今の値）。</param>
public sealed record MatchListMvp(PlayerId PlayerId, Name Name);

/// <summary>画面 S5 の1行に出す、試合後のレビューの要約（レビューがあるときだけ）。</summary>
/// <param name="Mvp">MVP。いなければ null。</param>
public sealed record MatchListReview(MatchListMvp? Mvp);

/// <summary>画面 S5 の1行（ヴェルディの試合1つ）。モデルの予想は入れない（終了した試合では「モデルの予想を見る」で見る。脅威モデルの T11）。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Kickoff">キックオフの日時（UTC）。</param>
/// <param name="Status">試合の状態。</param>
/// <param name="WasSuspended">始まってから中断した試合か（答え合わせはしない。作業指示書 3-2c）。</param>
/// <param name="VerdySide">ヴェルディが、ホームとアウェイのどちらか。</param>
/// <param name="OpponentId">相手のチーム。</param>
/// <param name="OpponentName">相手のチームの名前。</param>
/// <param name="Score">90分のスコア（ヴェルディから見た向き）。終わっていなければ null。</param>
/// <param name="IsOpenForPredictions">今、予想を入れたり変えたりできるか（画面 S1、S2 と同じ決め方）。</param>
/// <param name="Prediction">自分の予想の要約。入れていなければ null。</param>
/// <param name="Review">試合後のレビューの要約。まだなければ null。</param>
public sealed record MatchListItem(
    MatchId MatchId,
    DateTimeOffset Kickoff,
    MatchStatus Status,
    bool WasSuspended,
    Side VerdySide,
    TeamId OpponentId,
    Name OpponentName,
    TeamScore? Score,
    bool IsOpenForPredictions,
    MatchListPrediction? Prediction,
    MatchListReview? Review);

/// <summary>画面 S5（試合一覧）。</summary>
/// <param name="Seasons">選べるシーズン（ヴェルディの試合があるシーズンだけ。最初の試合の日時の順）。</param>
/// <param name="Season">出しているシーズン。</param>
/// <param name="Matches">そのシーズンのヴェルディの試合（キックオフの順。同じ日時なら試合の ID の順）。ヴェルディの試合がないシーズンでは空。</param>
public sealed record MatchListView(IReadOnlyList<Season> Seasons, Season Season, IReadOnlyList<MatchListItem> Matches);

/// <summary>
/// 画面 S5（試合一覧）に、1シーズン分のヴェルディの試合と、その試合の自分の予想とレビューの要約を出す（作業指示書 3-2d）。
/// 読むだけで、何も書き込まない。モデルの予想は読まない（一覧には次の試合も入るため。脅威モデルの T11。
/// 依存ルールのテストの ScreenReadTests で確かめる。終了した試合のモデルの予想は、「モデルの予想を見る」操作で試合ごとに見る）。
/// シーズンを指定しなければ、いちばん新しい終わった試合のシーズン（まだなければ、いちばん新しいシーズン）を出す。
/// 予想とレビューは、試合ごとではなく、まとめて読む。ヴェルディの試合が1つもないときは、失敗にせず null を返す。
/// 試合があるのにヴェルディのチームが見つからないのは、設定の誤りなので失敗にする（画面 S1 と同じ）。
/// </summary>
public sealed class ListMatches(
    IMatchRepository matches,
    ITeamRepository teams,
    IMyPredictionRepository predictions,
    IMatchReviewRepository reviews,
    IPlayerRepository players,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    /// <param name="season">
    /// 出すシーズン（「2025」か「2026-27」の形）。null なら、いちばん新しい終わった試合のシーズン（まだなければ、いちばん新しいシーズン）。
    /// 形が正しくなければ（空の文字列も）、何かを読む前に <c>season.invalid</c> を返す（作業指示書 3-3）。
    /// </param>
    /// <param name="cancellationToken">取り消し。</param>
    public async Task<Result<MatchListView?>> ExecuteAsync(string? season, CancellationToken cancellationToken)
    {
        Season? requested = null;
        if (season is not null)
        {
            var created = Season.Create(season);
            if (created.IsFailure)
            {
                return Result.Failure<MatchListView?>(created.Error);
            }

            requested = created.Value;
        }

        var schedule = await matches.ListAsync(cancellationToken);
        if (schedule.Count == 0)
        {
            return Result.Success<MatchListView?>(null);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<MatchListView?>(ApplicationErrors.VerdyNotRegistered);
        }

        var verdyMatches = schedule.Where(m => m.SideOf(verdyTeamId.Value) is not null).ToList();
        if (verdyMatches.Count == 0)
        {
            return Result.Success<MatchListView?>(null);
        }

        var seasons = verdyMatches
            .GroupBy(m => m.Season)
            .OrderBy(g => g.Min(m => m.Kickoff.Utc))
            .ThenBy(g => g.Key.Value, StringComparer.Ordinal)
            .Select(g => g.Key)
            .ToList();
        var shown = requested ?? DefaultSeason(verdyMatches, seasons);
        var rows = verdyMatches
            .Where(m => m.Season == shown)
            .OrderBy(m => m.Kickoff.Utc)
            .ThenBy(m => m.Id.Value)
            .ToList();

        var matchIds = rows.Select(m => m.Id).ToList();
        var predictionsByMatch = (await predictions.ListByMatchesAsync(matchIds, cancellationToken)).ToDictionary(p => p.MatchId);
        var reviewsByMatch = (await reviews.ListByMatchesAsync(matchIds, cancellationToken)).ToDictionary(r => r.MatchId);
        var teamsById = (await teams.ListAsync(cancellationToken)).ToDictionary(t => t.Id);
        var playersById = (await players.ListAsync(cancellationToken)).ToDictionary(p => p.Id);

        // 入れられるかを、どの行も同じ時刻で決める（キックオフの瞬間に読み直すと、行によって判定が食い違うため）
        var now = new InstantClock(clock.GetUtcNow());
        List<MatchListItem> items = [.. rows.Select(match =>
        {
            var side = match.SideOf(verdyTeamId.Value)!.Value;
            var opponentId = side == Side.Home ? match.AwayTeamId : match.HomeTeamId;
            var opponent = teamsById.GetValueOrDefault(opponentId)
                ?? throw new InvalidOperationException("試合のチームが、チームの一覧にありません: " + opponentId.Value);
            return new MatchListItem(
                match.Id,
                match.Kickoff.Utc,
                match.Status,
                match.WasSuspended,
                side,
                opponentId,
                opponent.Name,
                match.Score?.ToTeamScore(side),
                match.IsOpenForPredictions(now),
                predictionsByMatch.GetValueOrDefault(match.Id) is { } prediction ? PredictionOf(prediction) : null,
                reviewsByMatch.GetValueOrDefault(match.Id) is { } review ? ReviewOf(review, playersById) : null);
        })];

        return Result.Success<MatchListView?>(new MatchListView(seasons, shown, items));
    }

    // いちばん新しい終わった試合のシーズン（同じ日時なら試合の ID の大きいほう）。終わった試合がまだなければ、いちばん新しいシーズン
    // （シーズンの合間に次のシーズンの日程が入っても、終わった試合のある、今のシーズンを開くため）
    private static Season DefaultSeason(IReadOnlyList<Match> verdyMatches, IReadOnlyList<Season> seasons) =>
        verdyMatches
            .Where(m => m.Status == MatchStatus.Finished)
            .OrderByDescending(m => m.Kickoff.Utc)
            .ThenByDescending(m => m.Id.Value)
            .FirstOrDefault()?.Season
        ?? seasons[^1];

    private static MatchListPrediction PredictionOf(MyPrediction prediction) =>
        new(prediction.Choice, prediction.PredictedScore, prediction.ModelRevealedAt is not null, prediction.ChangedAfterModelRevealed);

    // 名簿の選手は消さない（在籍中でなくするだけ）ので、MVP の選手が名簿にないのは、データかプログラムの誤り
    private static MatchListReview ReviewOf(MatchReview review, Dictionary<PlayerId, Player> playersById)
    {
        if (review.Mvp is not { } mvp)
        {
            return new MatchListReview(Mvp: null);
        }

        var player = playersById.GetValueOrDefault(mvp.PlayerId)
            ?? throw new InvalidOperationException("レビューの MVP が、選手名簿にありません: " + mvp.PlayerId.Value);
        return new MatchListReview(new MatchListMvp(player.Id, player.Name));
    }
}
