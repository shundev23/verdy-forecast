using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Reviews;

/// <summary>試合後のレビューに関する失敗。</summary>
public static class ReviewErrors
{
    public static readonly DomainError RatingOutOfRange = new("rating.outOfRange", "採点は1.0〜10.0にしてください。");

    public static readonly DomainError RatingInvalidStep = new("rating.invalidStep", "採点は0.5刻みにしてください。");

    public static readonly DomainError MinutesOutOfRange = new("appearance.minutesOutOfRange", "出場時間は1〜120分にしてください。");

    public static readonly DomainError CountOutOfRange = new("appearance.countOutOfRange", "得点、アシスト、オウンゴールは、1人0〜10にしてください。");

    public static readonly DomainError YellowCardsOutOfRange = new("appearance.yellowCardsOutOfRange", "警告は0〜2枚にしてください。");

    public static readonly DomainError SecondYellowWithoutSendingOff = new("appearance.secondYellowWithoutSendingOff", "警告が2枚のときは、退場にしてください。");

    public static readonly DomainError PlayerNotAppeared = new("review.playerNotAppeared", "出場していない選手です。先に出場の記録を入れてください。");

    /// <summary>入力の誤りではなく試合の今の状態によるので、API では 409 にする。</summary>
    public static readonly DomainError MatchNotFinished = new("review.matchNotFinished", "終わった試合（スコアがある試合）でないと、参考点は計算できません。");

    public static readonly DomainError NotVerdyMatch = new("review.notVerdyMatch", "ヴェルディが出ない試合です。");

    public static readonly DomainError PlayerNotInRoster = new("review.playerNotInRoster", "出場した選手が、選手名簿にいません。先に名簿に登録してください。");

    public static readonly DomainError PossessionOutOfRange = new("stats.possessionOutOfRange", "ボール支配率は0〜100%にしてください。");

    public static readonly DomainError StatsValueOutOfRange =
        new("stats.valueOutOfRange", "シュート、枠内シュート、コーナーキックは0〜99、スプリントは0〜999、走行距離は0〜200kmにしてください。");

    public static readonly DomainError DistanceInvalidStep = new("stats.distanceInvalidStep", "走行距離は、小数第3位まで（0.001km刻み）にしてください。");

    public static readonly DomainError ShotsOnTargetExceedShots = new("stats.shotsOnTargetExceedShots", "枠内シュートは、シュートの数以下にしてください。");

    public static readonly DomainError PossessionNotTotal = new("stats.possessionNotTotal", "両チームのボール支配率を入れるときは、合計を100%にしてください。");

    /// <summary>メモが長すぎる（<see cref="ReviewMemo"/>。作業指示書 D10）。</summary>
    public static readonly DomainError MemoTooLong = new("review.memoTooLong", "メモは2,000文字以内にしてください。");
}
