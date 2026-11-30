using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Reviews;

/// <summary>画面 S3 に出す、出場した選手1人の記録と採点。</summary>
/// <param name="Appearance">出場の記録（保存で送る値のすべて。選手の ID も、この中にある）。</param>
/// <param name="PlayerName">選手の名前（名簿の今の値）。</param>
/// <param name="ShirtNumber">背番号（名簿の今の値）。</param>
/// <param name="Position">ポジション（名簿の今の値。参考点は、保存したときのポジションで計算してある）。</param>
/// <param name="Reference">参考点（保存したときに計算した値。出場15分未満などで、ないときは null。作業指示書 D6）。</param>
/// <param name="Final">自分が付けた最終点。付けていなければ null。</param>
public sealed record ReviewAppearance(
    PlayerAppearance Appearance,
    Name PlayerName,
    ShirtNumber ShirtNumber,
    Position Position,
    RatingScore? Reference,
    RatingScore? Final);

/// <summary>画面 S3 に出す MVP。</summary>
/// <param name="PlayerId">選手。</param>
/// <param name="PlayerName">選手の名前（名簿の今の値）。</param>
/// <param name="IsManual">自分が手で選んだか。false なら、作業指示書 D7 の決まりで自動で決めた MVP。</param>
public sealed record ReviewMvp(PlayerId PlayerId, Name PlayerName, bool IsManual);

/// <summary>画面 S3 に出す、レビューに付けた戦術タグ。</summary>
/// <param name="TagId">タグ。</param>
/// <param name="Name">タグの名前（マスタの今の値）。</param>
/// <param name="Kind">良かった点か、悪かった点か（マスタの種類）。</param>
/// <param name="Source">AI の候補から選んだか、自分で選んだか。</param>
/// <param name="IsActive">タグが使用中か（使用中でなくしたタグも、付いたまま残る）。</param>
public sealed record ReviewTagDetails(TagId TagId, Name Name, TagKind Kind, TagSource Source, bool IsActive);

/// <summary>
/// 画面 S3 に出す、保存してあるレビュー。保存で送る値（<see cref="SaveMatchReviewCommand"/>）は、すべて入っている
/// （保存は毎回レビューの全体を置き換えるので、画面で一部を直して保存し直しても、ほかの値が消えないように）。
/// </summary>
/// <param name="Appearances">出場した選手の記録と採点（背番号の順。同じ番号なら選手の ID の順）。採点は、出場した選手にだけある。</param>
/// <param name="Mvp">MVP。いなければ null。</param>
/// <param name="Tags">付けた戦術タグ（種類の順。同じ種類なら、作った順＝タグの ID の順）。</param>
/// <param name="Memo">メモ（入れていなければ空）。</param>
/// <param name="Stats">ヴェルディと相手のスタッツ（入れていない項目は null）。入れていなければ null。</param>
public sealed record MatchReviewDetails(
    IReadOnlyList<ReviewAppearance> Appearances,
    ReviewMvp? Mvp,
    IReadOnlyList<ReviewTagDetails> Tags,
    string Memo,
    MatchStats? Stats);

/// <summary>画面 S3 で、レビューに入れられる選手（選手名簿の1人）。</summary>
/// <param name="PlayerId">選手。</param>
/// <param name="Name">名前。</param>
/// <param name="ShirtNumber">背番号。</param>
/// <param name="Position">ポジション。</param>
/// <param name="IsActive">在籍中か（在籍中でない選手も、過去の試合のために入れられる）。</param>
public sealed record SelectablePlayer(PlayerId PlayerId, Name Name, ShirtNumber ShirtNumber, Position Position, bool IsActive);

/// <summary>画面 S3 で、レビューに付けられる戦術タグ。</summary>
/// <param name="TagId">タグ。</param>
/// <param name="Name">名前。</param>
/// <param name="Kind">良かった点か、悪かった点か。</param>
/// <param name="IsActive">使用中か（使用中でないタグは、このレビューにもう付いているときだけ出る）。</param>
public sealed record SelectableTag(TagId TagId, Name Name, TagKind Kind, bool IsActive);

/// <summary>画面 S3（試合後のレビュー）。</summary>
/// <param name="MatchId">試合。</param>
/// <param name="Season">シーズン。</param>
/// <param name="Kickoff">キックオフの日時（UTC）。</param>
/// <param name="Status">試合の状態。</param>
/// <param name="WasSuspended">始まってから中断した試合か（答え合わせはしない。作業指示書 3-2c）。</param>
/// <param name="VerdySide">ヴェルディが、ホームとアウェイのどちらか。</param>
/// <param name="OpponentId">相手のチーム。</param>
/// <param name="OpponentName">相手のチームの名前。</param>
/// <param name="Score">90分のスコア（ヴェルディから見た向き）。終わっていなければ null。</param>
/// <param name="CanEdit">今、レビューを入れたり変えたりできるか（終わった試合だけ）。</param>
/// <param name="Review">保存してあるレビュー。まだなければ null。</param>
/// <param name="Players">入れられる選手（選手名簿の全員。背番号の順。同じ番号なら選手の ID の順）。</param>
/// <param name="Tags">付けられる戦術タグ（使用中のタグと、このレビューにもう付いているタグ。種類の順。同じ種類なら作った順）。</param>
public sealed record MatchReviewView(
    MatchId MatchId,
    Season Season,
    DateTimeOffset Kickoff,
    MatchStatus Status,
    bool WasSuspended,
    Side VerdySide,
    TeamId OpponentId,
    Name OpponentName,
    TeamScore? Score,
    bool CanEdit,
    MatchReviewDetails? Review,
    IReadOnlyList<SelectablePlayer> Players,
    IReadOnlyList<SelectableTag> Tags);

/// <summary>
/// 画面 S3（試合後のレビュー）に、ヴェルディの試合と、保存してあるレビューと、入れられる選手とタグを出す（作業指示書 3-2d）。
/// 読むだけで、何も書き込まない。モデルの出力は読まない（脅威モデルの T11。依存ルールのテストの ScreenReadTests で確かめる）。
/// 返すレビューには、保存で送る値がすべて入っている（画面で直して、そのまま保存し直せるように）。
/// 参考点は、保存したときに計算した値を返す（この取得では計算し直さない。名簿のポジションや試合のスコアが変わったあとは、
/// 保存し直すと計算し直される）。付けられるタグは、保存と同じ決まり（Domain の <see cref="ReviewTagRule"/>）で選ぶ。
/// レビューがまだないときは、失敗にせず、レビューを null で返す。
/// </summary>
public sealed class GetMatchReview(
    IMatchRepository matches,
    ITeamRepository teams,
    IPlayerRepository players,
    ITagRepository tags,
    IMatchReviewRepository reviews,
    VerdyTeamSettings verdyTeam)
{
    public async Task<Result<MatchReviewView>> ExecuteAsync(MatchId matchId, CancellationToken cancellationToken)
    {
        var match = await matches.FindAsync(matchId, cancellationToken);
        if (match is null)
        {
            return Result.Failure<MatchReviewView>(ApplicationErrors.MatchNotFound);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<MatchReviewView>(ApplicationErrors.VerdyNotRegistered);
        }

        var verdySide = match.SideOf(verdyTeamId.Value);
        if (verdySide is null)
        {
            return Result.Failure<MatchReviewView>(ReviewErrors.NotVerdyMatch);
        }

        var opponentId = verdySide == Side.Home ? match.AwayTeamId : match.HomeTeamId;
        var opponent = await teams.FindAsync(opponentId, cancellationToken)
            ?? throw new InvalidOperationException("試合のチームが、チームの一覧にありません: " + opponentId.Value);
        var roster = await players.ListAsync(cancellationToken);
        var masterTags = await tags.ListAsync(cancellationToken);
        var review = await reviews.FindByMatchAsync(match.Id, cancellationToken);

        return Result.Success(new MatchReviewView(
            match.Id,
            match.Season,
            match.Kickoff.Utc,
            match.Status,
            match.WasSuspended,
            verdySide.Value,
            opponentId,
            opponent.Name,
            match.Score?.ToTeamScore(verdySide.Value),
            CanEdit: match.Score is not null,
            review is null ? null : DetailsOf(review, roster, masterTags),
            [.. roster
                .OrderBy(p => p.ShirtNumber.Value)
                .ThenBy(p => p.Id.Value)
                .Select(p => new SelectablePlayer(p.Id, p.Name, p.ShirtNumber, p.Position, p.IsActive))],
            [.. masterTags
                .Where(t => ReviewTagRule.CanAttach(t, review))
                .OrderBy(t => t.Kind)
                .ThenBy(t => t.Id.Value)
                .Select(t => new SelectableTag(t.Id, t.Name, t.Kind, t.IsActive))]));
    }

    // 名簿とタグのマスタは消さない（在籍中でない、使用中でない、にするだけ）ので、レビューの選手やタグが見つからないのは、データかプログラムの誤り
    private static MatchReviewDetails DetailsOf(MatchReview review, IReadOnlyList<Player> roster, IReadOnlyList<Tag> masterTags)
    {
        var playersById = roster.ToDictionary(p => p.Id);
        var tagsById = masterTags.ToDictionary(t => t.Id);

        var appearances = review.Appearances
            .Select(appearance =>
            {
                var player = PlayerOf(playersById, appearance.PlayerId);
                var rating = review.Ratings.SingleOrDefault(r => r.PlayerId == appearance.PlayerId);
                return new ReviewAppearance(appearance, player.Name, player.ShirtNumber, player.Position, rating?.Reference, rating?.Final);
            })
            .OrderBy(a => a.ShirtNumber.Value)
            .ThenBy(a => a.Appearance.PlayerId.Value)
            .ToList();

        var mvp = review.Mvp is { } selection
            ? new ReviewMvp(selection.PlayerId, PlayerOf(playersById, selection.PlayerId).Name, selection.IsManual)
            : null;

        var reviewTags = review.Tags
            .Select(reviewTag =>
            {
                var tag = tagsById.GetValueOrDefault(reviewTag.TagId)
                    ?? throw new InvalidOperationException("レビューのタグが、タグのマスタにありません: " + reviewTag.TagId.Value);
                return new ReviewTagDetails(tag.Id, tag.Name, tag.Kind, reviewTag.Source, tag.IsActive);
            })
            .OrderBy(t => t.Kind)
            .ThenBy(t => t.TagId.Value)
            .ToList();

        return new MatchReviewDetails(appearances, mvp, reviewTags, review.Memo, review.Stats);
    }

    private static Player PlayerOf(Dictionary<PlayerId, Player> playersById, PlayerId playerId) =>
        playersById.GetValueOrDefault(playerId)
            ?? throw new InvalidOperationException("レビューの選手が、選手名簿にありません: " + playerId.Value);
}
