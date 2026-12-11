using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Matches;

/// <summary>
/// 試合結果の取り込みで、取得元の試合1つを反映しなかった理由（作業指示書 3-2c）。取り込みの結果に入れて、ログに出す（失敗にはしない）。
/// 前の5つは、形式は正しいが使えない値（取り込まない項目）。あとの4つは、取り込み済みの試合との食い違い（取り込み済みの値を変えない）。
/// </summary>
public static class ImportErrors
{
    public static readonly DomainError KickoffOutsideSeason = new(
        "import.kickoffOutsideSeason",
        "キックオフが、シーズンの期間に入っていません。日程の日時の誤りとみなして、取り込みません。");

    public static readonly DomainError FinishedWithoutKickoff = new("import.finishedWithoutKickoff", "終わった試合なのに、キックオフの日時がありません。");

    public static readonly DomainError FinishedWithoutScore = new("import.finishedWithoutScore", "終わった試合なのに、両チームの得点がそろっていません。");

    public static readonly DomainError FinishedBeforeKickoff = new("import.finishedBeforeKickoff", "終わった試合なのに、キックオフが今より前ではありません。");

    public static readonly DomainError KickoffUndecided = new("import.kickoffUndecided", "日時が決まっていない試合は、新しく足せません。日時が決まってから取り込みます。");

    public static readonly DomainError DifferentMatch = new(
        "import.differentMatch",
        "取得元の試合のシーズンかチームが、取り込み済みの試合と違います。取り込み済みの試合は変えません。");

    public static readonly DomainError FinishedKickoffDiffers = new(
        "import.finishedKickoffDiffers",
        "終わった試合のキックオフが、取得元の日時と違います。取り込み済みの日時は変えません。");

    public static readonly DomainError FinishedNotFinishedInSource = new(
        "import.finishedNotFinishedInSource",
        "終わった試合が、取得元では終わっていません。取り込み済みの結果は変えません。");

    public static readonly DomainError KickoffMovedLaterAfterKickoff = new(
        "import.kickoffMovedLaterAfterKickoff",
        "キックオフを過ぎた試合のキックオフが、延期や中断にならずに、後ろに動いたか、決まっていない状態になりました。取り込み済みの日時は変えません（予想はロックしたまま）。");
}
