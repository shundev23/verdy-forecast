using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Reviews;

/// <summary>
/// 試合後のレビューの入力（画面 S3）。毎回レビューの全体を送り、入っていないもの（出場の記録、最終点、タグ）は消したとみなす。
/// メモとスタッツも、null なら保存してあるものを消す（スタッツは、どの項目も空のときも消す）。
/// 一覧、一覧の要素、スタッツの両チームの値は null にしない（空の一覧にする。null なら input.invalid。作業指示書 3-3）。
/// </summary>
/// <param name="MatchId">試合。</param>
/// <param name="Appearances">出場した選手の記録。</param>
/// <param name="FinalRatings">自分が付けた最終点（付けた選手だけ）。参考点は保存のときに計算する。</param>
/// <param name="ManualMvp">手で選んだ MVP。null なら自動で決める（作業指示書 D7）。</param>
/// <param name="Tags">付けた戦術タグ。</param>
/// <param name="Memo">メモ（2,000文字まで。作業指示書 D10）。null なら空にする。</param>
/// <param name="Stats">スタッツ。null か、どの項目も空なら、入れていない状態にする（保存してあるスタッツも消す）。</param>
public sealed record SaveMatchReviewCommand(
    MatchId MatchId,
    IReadOnlyList<AppearanceInput> Appearances,
    IReadOnlyList<FinalRatingInput> FinalRatings,
    PlayerId? ManualMvp,
    IReadOnlyList<ReviewTagInput> Tags,
    string? Memo,
    MatchStatsInput? Stats);

/// <summary>1人の出場の記録（<see cref="PlayerAppearance"/> の値）。</summary>
public sealed record AppearanceInput(PlayerId PlayerId, int Minutes, int Goals, int Assists, int YellowCards, bool SentOff, int OwnGoals);

/// <summary>1人の最終点。</summary>
public sealed record FinalRatingInput(PlayerId PlayerId, decimal Score);

/// <summary>付けた戦術タグと、その選び方（AI の候補からか、自分でか）。</summary>
public sealed record ReviewTagInput(TagId TagId, TagSource Source);

/// <summary>ヴェルディと相手のスタッツ。</summary>
public sealed record MatchStatsInput(TeamStatsInput Verdy, TeamStatsInput Opponent);

/// <summary>1チームのスタッツ（<see cref="TeamMatchStats"/> の値）。入れない項目は null。</summary>
public sealed record TeamStatsInput(int? PossessionPercent, int? Shots, int? ShotsOnTarget, int? CornerKicks, decimal? DistanceKm, int? Sprints);
