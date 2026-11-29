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

    public static readonly DomainError TagNotFound = new("tag.notFound", "戦術タグが見つかりません。");

    /// <summary>使用中でないタグは、すでに付いているレビューに残すことはできるが、新しく付けることはできない。</summary>
    public static readonly DomainError TagInactive = new("tag.inactive", "使用中でない戦術タグは、新しく付けられません。");
}
