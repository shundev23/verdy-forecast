using VerdyForecast.Domain.Common;

namespace VerdyForecast.Application.Common;

/// <summary>
/// ユースケースが返す、想定した失敗のうち、Domain のエラーにないもの。Code の形は Domain のエラーとそろえ、層をまたいでも重ねない。
/// API の応答の状態は、Domain のエラーと同じく、注記がなければ 400（入力の誤り）にする。今の状態によるもの（ロック中、試合が終わっていないなど）は
/// 409 と注記する（対応づけは作業指示書 5-5）。
/// </summary>
public static class ApplicationErrors
{
    /// <summary>API では 404 にする。</summary>
    public static readonly DomainError MatchNotFound = new("match.notFound", "試合が見つかりません。");

    /// <summary>ヴェルディのチームは、試合結果を取り込むと登録される。入力の誤りではなく今の状態によるので、API では 409 にする。</summary>
    public static readonly DomainError VerdyNotRegistered = new("team.verdyNotRegistered", "ヴェルディのチームが、まだ登録されていません。先に試合結果を取り込んでください。");

    /// <summary>API では 404 にする。</summary>
    public static readonly DomainError PredictionNotFound = new("prediction.notFound", "この試合の予想は、まだ入れていません。");

    public static readonly DomainError PercentagesIncomplete = new("prediction.percentagesIncomplete", "％を入れるときは、勝ち・分け・負けの3つとも入れてください。");

    public static readonly DomainError DuplicatePlayer = new("review.duplicatePlayer", "同じ選手が2回以上入っています。");

    public static readonly DomainError DuplicateTag = new("review.duplicateTag", "同じ戦術タグが2回以上入っています。");

    /// <summary>レビューの入力に、戦術タグのマスタにないタグが入っている（入力の誤りなので 400。変えるタグが見つからない <see cref="TagNotFound"/> とは別）。</summary>
    public static readonly DomainError TagNotInMaster = new("review.tagNotInMaster", "戦術タグのマスタにないタグが入っています。");

    /// <summary>変える戦術タグが見つからない（画面 S6。3-2e）。API では 404 にする。</summary>
    public static readonly DomainError TagNotFound = new("tag.notFound", "戦術タグが見つかりません。");

    /// <summary>変える選手が見つからない（画面 S6。3-2e）。API では 404 にする。</summary>
    public static readonly DomainError PlayerNotFound = new("player.notFound", "選手が見つかりません。");

    /// <summary>使用中でないタグは、すでに付いているレビューに残すことはできるが、新しく付けることはできない。</summary>
    public static readonly DomainError TagInactive = new("tag.inactive", "使用中でない戦術タグは、新しく付けられません。");

    // 試合結果の取り込み（3-2c）で、取り込まなかった項目の理由。取り込みの結果に入れてログに出す（API では返さない）

    /// <summary>取得元での状態が、どれにも当てはまらない試合（没収試合など）。</summary>
    public static readonly DomainError ImportUnsupportedStatus = new("import.unsupportedStatus", "取得元での試合の状態が、取り込めるものではありません（没収試合など）。");

    /// <summary>試合かチームの、取得元での ID の取得元が、設定の取得元と違う（取得元は1つだけ。差し替えるときに結びつけを作る）。</summary>
    public static readonly DomainError ImportOtherSource = new("import.otherSource", "設定と違う取得元の ID が入っています。");

    /// <summary>取り込むシーズンとは違うシーズンの試合。</summary>
    public static readonly DomainError ImportOtherSeason = new("import.otherSeason", "取り込むシーズンとは違うシーズンの試合です。");

    /// <summary>
    /// 取得を試した記録（FetchLogs）に入れる。取得元を呼んでから形式を確かめ終えるまで（受け取る、原本を保存する、形式を確かめる）が、
    /// 例外や取り消しで止まったとき。
    /// </summary>
    public static readonly DomainError ImportInterrupted = new("import.interrupted", "試合結果の取得から、形式の確認までの途中で止まりました。");
}
